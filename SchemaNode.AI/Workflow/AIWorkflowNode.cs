using System.Text.Json;
using System.Text.Json.Nodes;
using SchemaNode.AI.Options;
using SchemaNode.AI.Runtime;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;
using static SchemaNode.AI.Utility.Constant;
using ValueType = SchemaNode.Runtime.ValueType;

namespace SchemaNode.AI.Workflow;

/// <summary>
/// A small schema generation agent: it takes configuration, prompts and upstream workflow data,
/// and produces one validated payload of the declared target schema type. The model call is owned
/// by the unified <see cref="AIChatRuntime"/>.
/// </summary>
[Meta<Property.Workflow.WorkflowKind>(WORKFLOW_KIND_AI)]
[Meta<SchemaType>(NS_SYSTEM_WORKFLOW_AI_GENERATE)]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public sealed class AIWorkflowNode<T>
    : BaseWorkflow, IWorkflowSettings<AIWorkflowSettings>, IWorkflowSession<AIWorkflowSession>, IWorkflowPayload<T>
{
    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web);
    private string? _settingsError;
    private string? _target;

    /// <inheritdoc />
    public AIWorkflowSettings? Settings { get; set; }

    /// <inheritdoc />
    public override Task LoadAsync(SchemaContext context, WorkflowStepSchema schema, CancellationToken token = default)
    {
        _target = schema.GetProperty<AITargetProperty>()?.Value?.Trim();

        if (schema.State is { } state)
        {
            try
            {
                Settings = state.Deserialize<AIWorkflowSettings>(SettingsJson) ?? new AIWorkflowSettings();
            }
            catch (Exception ex)
            {
                _settingsError = ex.Message;
                Settings = new AIWorkflowSettings();
            }
        }

        Settings ??= new AIWorkflowSettings();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Generates and validates the value.
    /// </summary>
    /// <param name="context">The workflow context.</param>
    /// <param name="session">The node session, or null on the first call.</param>
    /// <param name="prompt">Optional text bound to the node's <c>prompt</c> argument.</param>
    /// <param name="input">
    /// Optional current workflow context object bound to the node's <c>input</c> argument.
    /// Prompt sources of kind <c>Context</c> serialize this object.
    /// </param>
    /// <returns>The updated session.</returns>
    public async Task<AIWorkflowSession?> ProcessAsync(
        WorkflowContext context,
        AIWorkflowSession? session,
        string? prompt = null,
        JsonNode? input = null)
    {
        session ??= new AIWorkflowSession();
        AIWorkflowSettings settings = Settings ?? new AIWorkflowSettings();

        if (_settingsError is not null)
        {
            context.Error(this, $"The AI workflow settings are invalid: {_settingsError}");
            return session;
        }

        string? targetName = _target;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            context.Error(this, "AI workflow requires the AI target property, for example 'test.minmax'.");
            return session;
        }

        ValueType? targetType = await context.GetNodeTypeAsync<ValueType>(targetName).ConfigureAwait(false);
        if (targetType is null)
        {
            context.Error(this, $"The AI workflow target schema type '{targetName}' could not be resolved.");
            return session;
        }

        AIChatRuntime? runtime = context.GetService<AIChatRuntime>();
        if (runtime is null)
        {
            context.Error(
                this,
                "AI workflow requires a registered AIChatRuntime. " +
                "Call AddSchemaChat or AddSchemaAiWorkflow on the host.");
            return session;
        }

        SchemaChatOptions aiOptions = context.GetService<SchemaChatOptions>() ?? new SchemaChatOptions();
        int maxRetries = Math.Clamp(settings.MaxRetries ?? 3, 0, 10);
        int maxMetadataChars = Math.Max(0, settings.MaxMetadataChars ?? 6000);

        (List<string> blocks, List<AIChatDataBlock> data) = BuildPromptBlocks(context, settings, prompt, input);
        AIWorkflowRunResult result;
        try
        {
            result = await AIWorkflowRunner.RunAsync(
                context,
                runtime,
                aiOptions,
                new AIWorkflowRunRequest
                {
                    TargetType = targetType,
                    MaxRetries = maxRetries,
                    SystemPrompt = settings.SystemPrompt,
                    Instruction = settings.Instruction,
                    PromptBlocks = blocks,
                    Data = data,
                    MaxMetadataChars = maxMetadataChars,
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            session.LastError = ex.Message;
            context.Error(this, $"AI workflow failed: {ex.Message}");
            return session;
        }

        session.Attempts += result.CallCount;
        if (result.Succeeded)
        {
            session.LastError = null;
            if (ToJsonNode(result.Value) is { } payload)
                context.LogWorkflow(this, payload);
            context.Done(this, result.Value);
            return session;
        }

        session.LastError = result.Error;
        context.Error(
            this,
            $"AI generation failed after {result.CallCount} attempt(s). " +
            $"Last validation error: {result.Error}");
        return session;
    }

    /// <inheritdoc />
    public Task ReleaseSessionAsync(WorkflowContext context, AIWorkflowSession? session) => Task.CompletedTask;

    private static (List<string> Text, List<AIChatDataBlock> Data) BuildPromptBlocks(
        WorkflowContext context,
        AIWorkflowSettings settings,
        string? prompt,
        JsonNode? input)
    {
        List<string> blocks = [];
        List<AIChatDataBlock> data = [];

        if (!string.IsNullOrWhiteSpace(prompt))
            blocks.Add("Call prompt:\n" + prompt.Trim());

        bool hasContextSource = false;
        foreach (AIWorkflowPromptSource source in settings.Prompts ?? [])
        {
            switch (source.Kind)
            {
                case AIWorkflowPromptSourceKind.Text:
                    if (!string.IsNullOrWhiteSpace(source.Text))
                        blocks.Add(FormatBlock(source.Label ?? "Instruction", source.Text));
                    break;

                case AIWorkflowPromptSourceKind.Context:
                    hasContextSource = true;
                    if (input is not null)
                        data.Add(new AIChatDataBlock(source.Label ?? "input", input.DeepClone()));
                    break;

                case AIWorkflowPromptSourceKind.Payload:
                    string sourceName = source.Node?.Trim() ?? string.Empty;
                    if (sourceName.Length == 0) break;

                    string path = source.Path?.Trim() ?? string.Empty;
                    string access = path.Length == 0 ? sourceName : $"{sourceName}.{path}";
                    IValueAccess? payload = context.GetWorkflowPayload(access);
                    if (payload is null)
                    {
                        blocks.Add($"[payload '{access}' is unavailable]");
                        break;
                    }

                    string? text = RenderPayload(payload);
                    if (string.IsNullOrWhiteSpace(text)) break;

                    string label = source.Label ?? $"PayloadField '{access}'";
                    try
                    {
                        data.Add(new AIChatDataBlock(label, JsonNode.Parse(text)));
                    }
                    catch (JsonException)
                    {
                        blocks.Add(FormatBlock(label, text));
                    }
                    break;
            }
        }

        if (input is not null && !hasContextSource)
            data.Add(new AIChatDataBlock("input", input.DeepClone()));

        return (blocks, data);
    }

    private static JsonNode? ToJsonNode(IValueAccess? value)
    {
        if (value is null) return null;
        string? text = RenderPayload(value);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    private static string FormatBlock(string label, string content)
        => $"{label}:\n{content.Trim()}";

    private static string? RenderPayload(IValueAccess payload)
    {
        if (payload.TryGetOriginal<JsonNode>(out JsonNode? original) && original is not null)
            return original.ToJsonString();

        if (payload.TryGetValue<JsonNode>(out JsonNode? value) && value is not null)
            return value.ToJsonString();

        if (payload.TryGetValue<object>(out object? raw) && raw is not null)
            return raw is JsonNode json ? json.ToJsonString() : JsonSerializer.Serialize(raw);

        return payload.ToString();
    }
}
