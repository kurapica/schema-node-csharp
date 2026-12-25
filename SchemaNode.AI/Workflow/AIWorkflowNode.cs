using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SchemaNode.AI.Runtime;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;
using static SchemaNode.AI.Utility.Constant;

namespace SchemaNode.AI.Workflow;

/// <summary>
/// A generic AI agent node: it takes configuration, prompts and upstream workflow data, calls the
/// unified <see cref="AIChatRuntime"/> once, and stores the model output as its payload. The payload
/// type comes from the workflow node configuration, which always selects a concrete type; the
/// content itself is decided by the model and no target schema is generated or validated here.
/// </summary>
[Meta<Property.Workflow.WorkflowKind>(WORKFLOW_KIND_AI)]
[Meta<SchemaType>(NS_SYSTEM_WORKFLOW_AI_NODE)]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public sealed class AIWorkflowNode<T>
    : BaseWorkflow, IWorkflowSettings<AIWorkflowSettings>, IWorkflowSession<AIWorkflowSession>, IWorkflowPayload<T>
{
    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web);
    private readonly object _logGate = new();
    private string? _settingsError;

    /// <inheritdoc />
    public AIWorkflowSettings? Settings { get; set; }

    /// <inheritdoc />
    public override Task LoadAsync(SchemaContext context, WorkflowStepSchema schema, CancellationToken token = default)
    {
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
    /// Streams the model answer into the workflow log and stores the accumulated answer as the node
    /// payload. Text deltas, tool activity and nested tool workflow logs are forwarded as they
    /// arrive so process-workflow-stream observes them in real time.
    /// </summary>
    /// <param name="context">The workflow context.</param>
    /// <param name="session">The node session, or null on the first call.</param>
    /// <param name="prompts">
    /// Prompt sources for this call. When null the prompt sources from the node settings are used.
    /// </param>
    /// <param name="tools">
    /// Tools exposed to the model for this call. When null the tools from the node settings are used.
    /// </param>
    /// <param name="noPublicTool">
    /// Whether the public tools are hidden for this call. When null the value from the node settings
    /// is used.
    /// </param>
    /// <returns>The updated session.</returns>
    public async Task<AIWorkflowSession?> ProcessAsync(
        WorkflowContext context,
        AIWorkflowSession? session,
        AIWorkflowPromptSource[]? prompts = null,
        [Meta<SchemaType>(typeof(AIToolType))] string[]? tools = null,
        bool? noPublicTool = null
        )
    {
        session ??= new AIWorkflowSession();
        AIWorkflowSettings settings = Settings ?? new AIWorkflowSettings();

        if (_settingsError is not null)
        {
            session.LastError = _settingsError;
            context.Error(this, $"The AI workflow settings are invalid: {_settingsError}");
            return session;
        }

        AIChatRuntime? runtime = context.GetService<AIChatRuntime>();
        if (runtime is null)
        {
            const string message = "AI workflow requires a registered AIChatRuntime. "
                + "Call AddSchemaChat or AddSchemaAiWorkflow on the host.";
            session.LastError = message;
            context.Error(this, message);
            return session;
        }

        // The call arguments win over the node settings so a workflow can pass its runtime input
        // (for example all parameters of a single AI node workflow) straight through. A missing
        // argument falls back to the matching settings value.
        (List<string> blocks, List<AIChatDataBlock> data) = BuildPromptBlocks(
            context,
            (prompts ?? []).Concat(settings.Prompts ?? []).DistinctBy(p => p.Label).ToArray());

        // Record this node's hosting workflow for the whole turn. The runtime hides it from the
        // implicit public tools but lets this node name it explicitly to recurse, and the chain is
        // copied into nested workflow contexts so the recursion bound applies to the whole call.
        AIWorkflowCallChain? previousChain = context.GetContextItem<AIWorkflowCallChain>();
        context.SetContextItem(new AIWorkflowCallChain(previousChain, context.WorkflowType?.Name));

        AIChatRuntimeResult? result = null;
        try
        {
            var request = new AIChatRuntimeRequest
            {
                Instruction = BuildInstruction(blocks),
                SystemInstruction = settings.SystemPrompt,
                Data = data,
                // The runtime merges these with the built-in tools and the host options unless
                // NoPublicTool is enabled, in which case only the tools above are used.
                ToolWorkflows = (tools ?? []).Concat(settings.Tools ?? []).Distinct().ToArray(),
                NoPublicTool = noPublicTool == true || settings.NoPublicTool,
                JsonOutput = PayloadType is SchemaNode.Runtime.StructType or SchemaNode.Runtime.ArrayType,
            };

            await foreach (AIChatRuntimeUpdate update in runtime
                               .StreamAsync(context, request, CancellationToken.None)
                               .ConfigureAwait(false))
            {
                if (update is AIChatRuntimeCompleted completed)
                {
                    result = completed.Result;
                    continue;
                }

                LogRuntimeUpdate(context, update);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            session.LastError = ex.Message;
            context.Error(this, $"AI workflow failed: {ex.Message}");
            return session;
        }
        finally
        {
            context.SetContextItem(previousChain);
        }

        if (result is null)
        {
            const string message = "The AI workflow returned no answer.";
            session.LastError = message;
            context.Error(this, message);
            return session;
        }

        if (!string.IsNullOrWhiteSpace(result.ErrorCode))
        {
            session.LastError = result.ErrorMessage ?? result.ErrorCode;
            context.Error(this, $"AI workflow failed: {session.LastError}");
            return session;
        }

        string text = result.Text.Trim();
        if (text.Length == 0)
        {
            const string message = "The AI workflow returned no answer.";
            session.LastError = message;
            context.Error(this, message);
            return session;
        }

        try
        {
            SetPayload(context, ToPayloadValue(text));
            session.LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            session.LastError = ex.GetBaseException().Message;
            context.Error(this, $"AI workflow failed to set the payload: {session.LastError}");
        }

        return session;
    }

    /// <summary>
    /// Mirrors the AI runtime tool activity into the workflow log so process-workflow-stream can
    /// observe the tool requests, their results and the workflow steps the tools execute.
    /// </summary>
    private void LogRuntimeUpdate(WorkflowContext context, AIChatRuntimeUpdate update)
    {
        lock (_logGate)
        {
            switch (update)
            {
                case AIChatRuntimeDelta delta:
                    context.LogWorkflow(this, new JsonObject
                    {
                        ["phase"] = "text_delta",
                        ["text"] = delta.Text,
                    });
                    break;

                case AIChatRuntimeToolStarted started:
                    context.LogWorkflow(this, new JsonObject
                    {
                        ["phase"] = "tool_request",
                        ["tool"] = started.Tool,
                        ["workflow"] = started.Workflow,
                        ["arguments"] = started.Arguments?.DeepClone(),
                    });
                    break;

                case AIChatRuntimeToolCompleted completed:
                    JsonObject message = new()
                    {
                        ["phase"] = "tool_result",
                        ["tool"] = completed.Tool,
                    };
                    if (!string.IsNullOrWhiteSpace(completed.Error))
                        message["error"] = completed.Error;

                    context.LogWorkflow(this, message, completed.Output);
                    break;

                case AIChatRuntimeWorkflowLog { Log.Step: not null } toolLog:
                    context.LogWorkflow(this, inner: toolLog.Log);
                    break;
            }
        }
    }

    /// <inheritdoc />
    public Task ReleaseSessionAsync(WorkflowContext context, AIWorkflowSession? session) => Task.CompletedTask;

    private static (List<string> Text, List<AIChatDataBlock> Data) BuildPromptBlocks(
        WorkflowContext context,
        IEnumerable<AIWorkflowPromptSource> prompts)
    {
        List<string> blocks = [];
        List<AIChatDataBlock> data = [];

        foreach (AIWorkflowPromptSource source in prompts)
        {
            switch (source.Kind)
            {
                case AIWorkflowPromptSourceKind.Text:
                    if (!string.IsNullOrWhiteSpace(source.Text))
                        blocks.Add(FormatBlock(source.Label ?? "Instruction", source.Text));
                    break;

                case AIWorkflowPromptSourceKind.Payload:
                    string access = source.Source?.Trim() ?? string.Empty;
                    IValueAccess? payload = !string.IsNullOrWhiteSpace(access) ? context.GetWorkflowPayload(access) : null;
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

        return (blocks, data);
    }

    private static string BuildInstruction(IReadOnlyList<string> blocks)
    {
        StringBuilder sb = new();
        foreach (string block in blocks)
        {
            if (string.IsNullOrWhiteSpace(block)) continue;
            sb.AppendLine(block.Trim());
            sb.AppendLine();
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Converts the model answer into a payload value. Valid JSON becomes a <see cref="JsonNode"/>,
    /// otherwise the raw text is used so a string-typed payload still works.
    /// </summary>
    private static object? ToPayloadValue(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return text;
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
