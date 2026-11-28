using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;
using SchemaNode.AI.Prompt;
using SchemaNode.AI.Tool;
using SchemaNode.Context;
using SchemaNode.Runtime;

namespace SchemaNode.AI.Runtime;

/// <summary>
/// The unified AI chat runtime. Both the chat assistant and the AI workflow node build a
/// three-part context (public prompt, dynamic prompt and structured data) and let this runtime own
/// the model/tool loop. Tools are always workflows; the runtime never distinguishes a plain
/// function from a full workflow.
/// </summary>
public sealed class AIChatRuntime
{
    private readonly SchemaChatOptions _options;
    private readonly IChatClient _chatClient;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<AIChatRuntime> _logger;
    private string? _publicPrompt;

    /// <summary>Creates the runtime.</summary>
    public AIChatRuntime(
        SchemaChatOptions options,
        IChatClient chatClient,
        ILoggerFactory loggerFactory,
        ILogger<AIChatRuntime> logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _chatClient = chatClient ?? throw new ArgumentNullException(nameof(chatClient));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Runs one non streaming turn and returns the final result.
    /// </summary>
    public async Task<AIChatRuntimeResult> CompleteAsync(
        SchemaContext context,
        AIChatRuntimeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        List<WorkflowTool> tools = await CreateToolsAsync(context, request.ToolWorkflows, cancellationToken).ConfigureAwait(false);
        List<ChatMessage> messages = await BuildMessagesAsync(context, request, tools, cancellationToken).ConfigureAwait(false);
        ChatOptions chatOptions = BuildChatOptions(request, tools);
        ToolCollector collector = new();

        using CancellationTokenSource timeout = CreateTimeoutSource(request, cancellationToken);
        try
        {
            ChatResponse response;
            if (tools.Count == 0)
            {
                response = await _chatClient.GetResponseAsync(messages, chatOptions, timeout.Token).ConfigureAwait(false);
            }
            else
            {
                FunctionInvokingChatClient client = CreateFunctionClient(collector, null);
                response = await client.GetResponseAsync(messages, chatOptions, timeout.Token).ConfigureAwait(false);
            }

            return new AIChatRuntimeResult
            {
                Text = response.Text ?? string.Empty,
                ToolCalls = collector.Calls.ToArray(),
                ToolErrors = collector.Errors.ToArray(),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failed("timeout", $"The AI request did not answer within {GetTimeoutSeconds(request)} seconds.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[AI] The runtime request failed.");
            return Failed("agent_error", ex.Message);
        }
    }

    /// <summary>
    /// Runs one streaming turn. Text deltas are yielded as they arrive; the final update always
    /// carries the completed result, including a failed result.
    /// </summary>
    public async IAsyncEnumerable<AIChatRuntimeUpdate> StreamAsync(
        SchemaContext context,
        AIChatRuntimeRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        List<WorkflowTool> tools;
        List<ChatMessage> messages;
        AIChatRuntimeResult? prepareFailure = null;
        try
        {
            tools = await CreateToolsAsync(context, request.ToolWorkflows, cancellationToken).ConfigureAwait(false);
            messages = await BuildMessagesAsync(context, request, tools, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[AI] Failed to prepare the runtime request.");
            tools = [];
            messages = [];
            prepareFailure = Failed("agent_error", ex.Message);
        }

        if (prepareFailure is not null)
        {
            yield return new AIChatRuntimeCompleted(prepareFailure);
            yield break;
        }

        ChatOptions chatOptions = BuildChatOptions(request, tools);
        ConcurrentQueue<AIChatRuntimeUpdate> events = new();
        ToolCollector collector = new();
        using CancellationTokenSource timeout = CreateTimeoutSource(request, cancellationToken);

        FunctionInvokingChatClient? invoking = tools.Count == 0 ? null : CreateFunctionClient(collector, events);
        IChatClient client = invoking ?? _chatClient;

        List<string> parts = [];
        AIChatRuntimeResult? failure = null;
        IAsyncEnumerator<ChatResponseUpdate> enumerator = client.GetStreamingResponseAsync(messages, chatOptions, timeout.Token).GetAsyncEnumerator(timeout.Token);

        try
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    failure = Failed("timeout", $"The AI request did not answer within {GetTimeoutSeconds(request)} seconds.");
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[AI] The streaming runtime request failed.");
                    failure = Failed("agent_error", ex.Message);
                    break;
                }

                if (!hasNext) break;

                foreach (AIChatRuntimeUpdate item in Drain(events))
                    yield return item;

                string? text = enumerator.Current.Text;
                if (!string.IsNullOrEmpty(text))
                {
                    parts.Add(text);
                    yield return new AIChatRuntimeDelta(text);
                }
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        foreach (AIChatRuntimeUpdate item in Drain(events))
            yield return item;

        yield return new AIChatRuntimeCompleted(failure ?? new AIChatRuntimeResult
        {
            Text = string.Concat(parts),
            ToolCalls = collector.Calls.ToArray(),
            ToolErrors = collector.Errors.ToArray(),
        });
    }

    private async Task<List<ChatMessage>> BuildMessagesAsync(
        SchemaContext context,
        AIChatRuntimeRequest request,
        IReadOnlyList<WorkflowTool> tools,
        CancellationToken cancellationToken)
    {
        _publicPrompt ??= await AIPromptBuilder.BuildPublicPromptAsync(context, _options, cancellationToken)
            .ConfigureAwait(false);

        List<ChatMessage> messages =
        [
            new ChatMessage(ChatRole.System, _publicPrompt),
            new ChatMessage(ChatRole.System, AIPromptBuilder.BuildDynamicPrompt(request, tools, _options)),
        ];

        if (!string.IsNullOrWhiteSpace(request.SystemInstruction))
            messages.Add(new ChatMessage(ChatRole.System, request.SystemInstruction.Trim()));

        if (AIPromptBuilder.BuildDataMessage(request.Data, _options) is { } data)
            messages.Add(data);

        foreach (AIChatTurn turn in request.History)
        {
            if (string.IsNullOrWhiteSpace(turn.Content)) continue;
            ChatRole role = turn.Role switch
            {
                AIChatRole.System => ChatRole.System,
                AIChatRole.Assistant => ChatRole.Assistant,
                _ => ChatRole.User,
            };
            messages.Add(new ChatMessage(role, turn.Content.Trim()));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.Instruction.Trim()));
        return messages;
    }

    private async Task<List<WorkflowTool>> CreateToolsAsync(
        SchemaContext context,
        IReadOnlyList<string> workflowNames,
        CancellationToken cancellationToken)
    {
        List<WorkflowTool> tools = [];

        // The public tools apply to every conversation; a workflow context also hides the workflow
        // that hosts the current call, so an AI node can never invoke itself as a tool.
        string? hostingWorkflow = (context as WorkflowContext)?.WorkflowType?.Name;
        IReadOnlyList<string> names = ResolveToolWorkflows(_options.ToolWorkflows, workflowNames, hostingWorkflow);
        if (names.Count == 0) return tools;

        HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (string workflowName in names)
        {
            WorkflowType? workflow;
            try
            {
                workflow = await context.GetNodeTypeAsync<WorkflowType>(workflowName).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[AI] The workflow tool '{Workflow}' could not be resolved.", workflowName);
                continue;
            }

            if (workflow is null)
            {
                _logger.LogWarning("[AI] The workflow tool '{Workflow}' does not exist.", workflowName);
                continue;
            }

            WorkflowTool tool = new(context, workflow, UniqueToolName(workflow.Name, usedNames));
            tools.Add(tool);
        }

        return tools;
    }

    /// <summary>
    /// Merges the public tool workflows with the ones requested by a single conversation, removes
    /// duplicates (case insensitive) and drops the workflow that hosts the current call. Order is
    /// preserved: public workflows first, then the conversation specific ones.
    /// </summary>
    internal static IReadOnlyList<string> ResolveToolWorkflows(
        IEnumerable<string?> publicWorkflows,
        IEnumerable<string?> requestedWorkflows,
        string? hostingWorkflow)
    {
        string? excluded = string.IsNullOrWhiteSpace(hostingWorkflow) ? null : hostingWorkflow.Trim();

        List<string> names = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string? workflow in publicWorkflows.Concat(requestedWorkflows))
        {
            string name = workflow?.Trim() ?? string.Empty;
            if (name.Length == 0 || !seen.Add(name)) continue;
            if (excluded is not null && name.Equals(excluded, StringComparison.OrdinalIgnoreCase)) continue;
            names.Add(name);
        }

        return names;
    }

    private static string UniqueToolName(string source, HashSet<string> used)
    {
        string sanitized = ToolName.From(source);
        string candidate = sanitized;
        int index = 2;
        while (!used.Add(candidate))
            candidate = $"{sanitized}_{index++}";
        return candidate;
    }

    private FunctionInvokingChatClient CreateFunctionClient(
        ToolCollector collector,
        ConcurrentQueue<AIChatRuntimeUpdate>? events)
    {
        FunctionInvokingChatClient client = new(_chatClient, _loggerFactory)
        {
            MaximumIterationsPerRequest = Math.Max(1, _options.MaxIterationsPerRequest),
            MaximumConsecutiveErrorsPerRequest = Math.Max(1, _options.MaxIterationsPerRequest),
            FunctionInvoker = async (invocation, token) =>
            {
                string name = invocation.CallContent.Name;
                collector.Calls.Enqueue(name);
                string? workflow = (invocation.Function as WorkflowTool)?.Workflow;
                events?.Enqueue(new AIChatRuntimeToolStarted(name, workflow));

                try
                {
                    object? value = await invocation.Function.InvokeAsync(invocation.Arguments, token)
                        .ConfigureAwait(false);
                    JsonNode? output = null;
                    if (value is string text)
                    {
                        try
                        {
                            output = JsonNode.Parse(text);
                        }
                        catch
                        {
                            output = JsonValue.Create(text);
                        }
                    }

                    events?.Enqueue(new AIChatRuntimeToolCompleted(name, output, null));
                    return value;
                }
                catch (Exception ex)
                {
                    collector.Errors.Enqueue($"{name}: {ex.Message}");
                    events?.Enqueue(new AIChatRuntimeToolCompleted(name, null, ex.Message));
                    throw;
                }
            },
        };

        return client;
    }

    private ChatOptions BuildChatOptions(AIChatRuntimeRequest request, IReadOnlyList<WorkflowTool> tools)
    {
        ChatOptions options = new()
        {
            ModelId = request.ModelId ?? _options.ModelId,
            Temperature = request.Temperature ?? _options.Temperature,
            MaxOutputTokens = request.MaxOutputTokens ?? _options.MaxOutputTokens,
        };

        if (tools.Count > 0)
        {
            options.Tools = tools.Cast<AITool>().ToList();
            options.AllowMultipleToolCalls = true;
        }

        if (request.JsonOutput)
            options.ResponseFormat = ChatResponseFormat.Json;

        return options;
    }

    private CancellationTokenSource CreateTimeoutSource(
        AIChatRuntimeRequest request,
        CancellationToken cancellationToken)
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        int seconds = GetTimeoutSeconds(request);
        if (seconds > 0)
            source.CancelAfter(TimeSpan.FromSeconds(seconds));
        return source;
    }

    private int GetTimeoutSeconds(AIChatRuntimeRequest request)
        => request.TimeoutSeconds ?? _options.RequestTimeoutSeconds;

    private static IEnumerable<AIChatRuntimeUpdate> Drain(ConcurrentQueue<AIChatRuntimeUpdate> events)
    {
        while (events.TryDequeue(out AIChatRuntimeUpdate? item))
            yield return item;
    }

    private static AIChatRuntimeResult Failed(string code, string message)
        => new() { ErrorCode = code, ErrorMessage = message };

    /// <summary>Captures the tool calls and errors observed during one turn.</summary>
    private sealed class ToolCollector
    {
        public ConcurrentQueue<string> Calls { get; } = new();
        public ConcurrentQueue<string> Errors { get; } = new();
    }
}

/// <summary>Sanitizes a workflow name into a model tool name.</summary>
internal static class ToolName
{
    public static string From(string name)
    {
        string source = string.IsNullOrWhiteSpace(name) ? "workflow" : name.Trim();
        char[] chars = new char[Math.Min(source.Length, 64)];
        for (int index = 0; index < chars.Length; index++)
        {
            char ch = source[index];
            chars[index] = char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_';
        }

        string result = new string(chars).Trim('_');
        if (result.Length == 0) result = "workflow";
        if (char.IsDigit(result[0])) result = "wf_" + result[..Math.Min(result.Length, 61)];
        return result;
    }
}


/// <summary>
/// One structured context block. The runtime serializes the blocks as a single JSON message instead
/// of restating already structured data as natural language.
/// </summary>
public sealed record AIChatDataBlock(string Name, JsonNode? Value);

/// <summary>
/// The runtime request shared by the chat assistant and the AI workflow node.
/// </summary>
public sealed class AIChatRuntimeRequest
{
    /// <summary>The task goal. Sent as the last user message.</summary>
    public string Instruction { get; init; } = string.Empty;

    /// <summary>Optional extra system instruction supplied by the caller.</summary>
    public string? SystemInstruction { get; init; }

    /// <summary>Structured data blocks, serialized as one JSON object.</summary>
    public IReadOnlyList<AIChatDataBlock> Data { get; init; } = [];

    /// <summary>Previous conversation turns.</summary>
    public IReadOnlyList<AIChatTurn> History { get; init; } = [];

    /// <summary>Workflow type names exposed to the model as tools.</summary>
    public IReadOnlyList<string> ToolWorkflows { get; init; } = [];

    /// <summary>Whether the model must answer with one JSON value.</summary>
    public bool JsonOutput { get; init; }

    /// <summary>Overrides the configured model.</summary>
    public string? ModelId { get; init; }

    /// <summary>Overrides the configured temperature.</summary>
    public float? Temperature { get; init; }

    /// <summary>Overrides the configured output token limit.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>Overrides the configured turn timeout.</summary>
    public int? TimeoutSeconds { get; init; }
}

/// <summary>The final result of one runtime call.</summary>
public sealed class AIChatRuntimeResult
{
    /// <summary>The assistant text. Empty when the model produced no text.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The tool (workflow) names invoked in order.</summary>
    public string[] ToolCalls { get; init; } = [];

    /// <summary>The tool invocation errors observed during the turn.</summary>
    public string[] ToolErrors { get; init; } = [];

    /// <summary>The error code for a failed turn, or null on success.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The error message for a failed turn.</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>An incremental update produced by <see cref="AIChatRuntime.StreamAsync"/>.</summary>
public abstract record AIChatRuntimeUpdate;

/// <summary>A chunk of assistant text.</summary>
public sealed record AIChatRuntimeDelta(string Text) : AIChatRuntimeUpdate;

/// <summary>A workflow tool started.</summary>
public sealed record AIChatRuntimeToolStarted(string Tool, string? Workflow) : AIChatRuntimeUpdate;

/// <summary>A workflow tool completed and produced its payload.</summary>
public sealed record AIChatRuntimeToolCompleted(string Tool, JsonNode? Output, string? Error) : AIChatRuntimeUpdate;

/// <summary>The final result of the turn.</summary>
public sealed record AIChatRuntimeCompleted(AIChatRuntimeResult Result) : AIChatRuntimeUpdate;
