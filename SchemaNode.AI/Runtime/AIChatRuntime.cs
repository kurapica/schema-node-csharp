using System.Collections.Concurrent;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;
using SchemaNode.AI.Prompt;
using SchemaNode.AI.Tool;
using SchemaNode.AI.Utility;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Workflow;

namespace SchemaNode.AI.Runtime;

/// <summary>
/// The unified AI chat runtime. Both the chat assistant and the AI schemaType node build a
/// three-part context (public prompt, dynamic prompt and structured data) and let this runtime own
/// the model/tool loop. Tools are functions or workflows; any other node kind is rejected.
/// </summary>
public sealed class AIChatRuntime
{
    /// <summary>
    /// Built-in public tools exposed to every conversation. The introspection functions let the
    /// model discover prototypes, kinds and type schemas at runtime; they are always merged with
    /// the host configured <see cref="SchemaChatOptions.ToolWorkflows"/>.
    /// </summary>
    private static readonly string[] DefaultToolWorkflows =
    [
        "system.schema.introspection.getentrykinds",
        "system.schema.introspection.getkindinfo",
        "system.schema.introspection.getkindproperties",
        "system.schema.introspection.getschema",
    ];

    private readonly SchemaChatOptions _options;
    private readonly IChatClient _chatClient;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<AIChatRuntime> _logger;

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
        CancellationToken cancellationToken = default,
        Action<AIChatRuntimeUpdate>? onUpdate = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        List<SchemaTool> tools = await CreateToolsAsync(
            context,
            request.ToolWorkflows,
            request.NoPublicTool,
            onUpdate,
            cancellationToken).ConfigureAwait(false);
        List<ChatMessage> messages = BuildMessages(context, request);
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
                FunctionInvokingChatClient client = CreateFunctionClient(collector, onUpdate);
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

        // Updates are produced by the model stream in the background so schemaType logs emitted while
        // a tool runs reach the caller immediately instead of waiting for the next model chunk.
        Channel<AIChatRuntimeUpdate> updates = Channel.CreateUnbounded<AIChatRuntimeUpdate>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        Action<AIChatRuntimeUpdate> onUpdate = update => updates.Writer.TryWrite(update);

        List<SchemaTool> tools;
        List<ChatMessage> messages;
        AIChatRuntimeResult? prepareFailure = null;
        try
        {
            tools = await CreateToolsAsync(
                context,
                request.ToolWorkflows,
                request.NoPublicTool,
                onUpdate,
                cancellationToken).ConfigureAwait(false);
            messages = BuildMessages(context, request);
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
        ToolCollector collector = new();
        using CancellationTokenSource timeout = CreateTimeoutSource(request, cancellationToken);
        CancellationToken timeoutToken = timeout.Token;

        FunctionInvokingChatClient? invoking = tools.Count == 0 ? null : CreateFunctionClient(collector, onUpdate);
        IChatClient client = invoking ?? _chatClient;

        _ = Task.Run(
            () => ProduceAsync(client, messages, chatOptions, collector, updates.Writer, request, timeoutToken, cancellationToken),
            CancellationToken.None);

        await foreach (AIChatRuntimeUpdate update in updates.Reader
                           .ReadAllAsync(cancellationToken)
                           .ConfigureAwait(false))
        {
            yield return update;
        }
    }

    /// <summary>
    /// Reads the model stream in the background and forwards deltas, tool progress and the final
    /// result through <paramref name="updates"/>.
    /// </summary>
    private async Task ProduceAsync(
        IChatClient client,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions chatOptions,
        ToolCollector collector,
        ChannelWriter<AIChatRuntimeUpdate> updates,
        AIChatRuntimeRequest request,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        List<string> parts = [];
        AIChatRuntimeResult? failure = null;

        try
        {
            await foreach (ChatResponseUpdate response in client
                               .GetStreamingResponseAsync(messages, chatOptions, timeoutToken)
                               .ConfigureAwait(false))
            {
                string? text = response.Text;
                if (string.IsNullOrEmpty(text)) continue;

                parts.Add(text);
                updates.TryWrite(new AIChatRuntimeDelta(text));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            updates.TryComplete(new OperationCanceledException(cancellationToken));
            return;
        }
        catch (OperationCanceledException)
        {
            failure = Failed("timeout", $"The AI request did not answer within {GetTimeoutSeconds(request)} seconds.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[AI] The streaming runtime request failed.");
            failure = Failed("agent_error", ex.Message);
        }

        updates.TryWrite(new AIChatRuntimeCompleted(failure ?? new AIChatRuntimeResult
        {
            Text = string.Concat(parts),
            ToolCalls = collector.Calls.ToArray(),
            ToolErrors = collector.Errors.ToArray(),
        }));
        updates.TryComplete();
    }

    private List<ChatMessage> BuildMessages(
        SchemaContext context,
        AIChatRuntimeRequest request)
    {
        List<ChatMessage> messages = [];

        // The final prompt has three parts only: the shared public prompt, the prompt supplied by
        // the request, and the tool definitions carried by the tool objects themselves.
        string publicPrompt = AIPromptBuilder.BuildPublicPrompt(context);
        if (!string.IsNullOrWhiteSpace(publicPrompt))
            messages.Add(new ChatMessage(ChatRole.System, publicPrompt));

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

    private async Task<List<SchemaTool>> CreateToolsAsync(
        SchemaContext context,
        IReadOnlyList<string> workflowNames,
        bool noPublicTool,
        Action<AIChatRuntimeUpdate>? onUpdate,
        CancellationToken cancellationToken)
    {
        List<SchemaTool> tools = [];

        // Public tools are implicit and must never re-enter a workflow that is already running the
        // current AI turn; in particular the workflow hosting the current call is always hidden from
        // them. A node may still expose its own hosting workflow explicitly, which enables recursive
        // AI tools; the active call chain bounds how often a workflow may be re-entered. When
        // NoPublicTool is set, only the tools requested by the caller are loaded so the context is
        // not filled with public tools.
        AIWorkflowCallChain? activeChain = GetActiveCallChain(context);
        IEnumerable<string> publicWorkflows = noPublicTool
            ? Enumerable.Empty<string>()
            : DefaultToolWorkflows.Concat(_options.ToolWorkflows);
        int maxRecursionDepth = Math.Max(1, _options.MaxToolRecursionDepth);
        IReadOnlyList<string> names = ResolveToolWorkflows(
            publicWorkflows,
            workflowNames,
            activeChain,
            maxRecursionDepth,
            workflow => _logger.LogWarning(
                "[AI] The recursive tool '{SchemaType}' was not exposed because its workflow is already active {Depth} times and the limit is {Limit}.",
                workflow,
                activeChain?.Count(workflow) ?? 0,
                maxRecursionDepth));
        if (names.Count == 0) return tools;

        HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (string workflowName in names)
        {
            SchemaNode.Runtime.NodeType? nodeType;
            try
            {
                nodeType = await context.GetNodeTypeAsync(workflowName).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[AI] The schemaType tool '{SchemaType}' could not be resolved.", workflowName);
                continue;
            }

            if (nodeType is null || nodeType is not FunctionType && nodeType is not WorkflowType)
            {
                _logger.LogWarning("[AI] The schemaType tool '{SchemaType}' does not exist.", workflowName);
                continue;
            }

            // A generic template cannot be called until its type arguments are supplied, and a
            // function that failed to load cannot run; neither can back a model tool.
            if (nodeType is FunctionType functionType)
            {
                if (functionType.IsGenericDefinition)
                {
                    _logger.LogWarning(
                        "[AI] The schemaType tool '{SchemaType}' is a generic template; instantiate it in the configuration.",
                        workflowName);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(functionType.Error))
                {
                    _logger.LogWarning(
                        "[AI] The schemaType tool '{SchemaType}' is invalid: {Error}",
                        workflowName,
                        functionType.Error);
                    continue;
                }
            }

            string toolName = UniqueToolName(nodeType.Name, usedNames);
            Action<WorkflowLog>? logSink = onUpdate is null
                ? null
                : log => onUpdate(new AIChatRuntimeWorkflowLog(
                    toolName,
                    nodeType.Name,
                    log.ID,
                    GetStepName(log),
                    log.Status,
                    log.Message,
                    SchemaChatJson.ToJsonNode(log.Payload),
                    log));
            if (nodeType is FunctionType funcType)                
                tools.Add(new SchemaTool(context, funcType, toolName, logSink));
            else if(nodeType is WorkflowType workflowType)
                tools.Add(new SchemaTool(context, workflowType, toolName, logSink));
        }

        return tools;
    }

    /// <summary>
    /// Gets the workflows that currently host an active AI call. The AI workflow node records its
    /// hosting workflow before it opens a turn, so a recursive tool call can be detected. When the
    /// runtime is called without that record (for example a chat turn that happens to run in a
    /// workflow context) the hosting workflow is still treated as active.
    /// </summary>
    private static AIWorkflowCallChain? GetActiveCallChain(SchemaContext context)
    {
        if (context.GetContextItem<AIWorkflowCallChain>() is { } chain) return chain;

        string? hostingWorkflow = (context as WorkflowContext)?.WorkflowType?.Name;
        return string.IsNullOrWhiteSpace(hostingWorkflow)
            ? null
            : new AIWorkflowCallChain(null, hostingWorkflow);
    }

    /// <summary>
    /// Merges the public tool workflows with the ones requested by a single conversation, removes
    /// duplicates (case insensitive) and applies the recursion policy. Order is preserved: public
    /// workflows first, then the conversation specific ones.
    /// Public workflows are implicit, so any workflow already active in the call chain is dropped.
    /// Requested workflows are explicit, so a node may re-enter its own hosting workflow until
    /// <paramref name="maxRecursionDepth"/> active calls of that workflow are reached.
    /// </summary>
    internal static IReadOnlyList<string> ResolveToolWorkflows(
        IEnumerable<string?> publicWorkflows,
        IEnumerable<string?> requestedWorkflows,
        AIWorkflowCallChain? activeChain,
        int maxRecursionDepth,
        Action<string>? onRecursionLimited = null)
    {
        int limit = Math.Max(1, maxRecursionDepth);

        List<string> names = [];
        HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? workflow in publicWorkflows)
        {
            string name = workflow?.Trim() ?? string.Empty;
            if (name.Length == 0 || added.Contains(name)) continue;
            if (activeChain is not null && activeChain.Contains(name)) continue;
            added.Add(name);
            names.Add(name);
        }

        foreach (string? workflow in requestedWorkflows)
        {
            string name = workflow?.Trim() ?? string.Empty;
            if (name.Length == 0 || added.Contains(name)) continue;
            if (activeChain is not null && activeChain.Count(name) >= limit)
            {
                onRecursionLimited?.Invoke(name);
                continue;
            }

            added.Add(name);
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
        Action<AIChatRuntimeUpdate>? onUpdate)
    {
        FunctionInvokingChatClient client = new(_chatClient, _loggerFactory)
        {
            MaximumIterationsPerRequest = Math.Max(1, _options.MaxIterationsPerRequest),
            MaximumConsecutiveErrorsPerRequest = Math.Max(1, _options.MaxIterationsPerRequest),
            FunctionInvoker = async (invocation, token) =>
            {
                string name = invocation.CallContent.Name;
                collector.Calls.Enqueue(name);
                string? schemaType = (invocation.Function as SchemaTool)?.SchemaType;
                onUpdate?.Invoke(new AIChatRuntimeToolStarted(
                    name,
                    schemaType,
                    ToArgumentsNode(invocation.Arguments)));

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

                    onUpdate?.Invoke(new AIChatRuntimeToolCompleted(name, output, null));
                    return value;
                }
                catch (Exception ex)
                {
                    collector.Errors.Enqueue($"{name}: {ex.Message}");
                    onUpdate?.Invoke(new AIChatRuntimeToolCompleted(name, null, ex.Message));
                    throw;
                }
            },
        };

        return client;
    }

    /// <summary>
    /// Converts the model supplied tool arguments into a detached JSON object for logging.
    /// </summary>
    private static JsonNode? ToArgumentsNode(AIFunctionArguments arguments)
    {
        if (arguments.Count == 0) return null;

        try
        {
            JsonObject result = [];
            foreach (KeyValuePair<string, object?> argument in arguments)
                result[argument.Key] = SchemaChatJson.ToJsonNode(argument.Value);
            return result;
        }
        catch
        {
            return null;
        }
    }

    private ChatOptions BuildChatOptions(AIChatRuntimeRequest request, IReadOnlyList<SchemaTool> tools)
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

        // Tool calling and the JSON response format cannot be combined on every OpenAI compatible
        // backend: Ollama drops the tool definitions when response_format is json_object and writes
        // the intended tool call as plain JSON content instead of invoking the tool. The loop must
        // stay functional, so the JSON format is only applied when no tool is exposed.
        if (request.JsonOutput && tools.Count == 0)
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

    /// <summary>
    /// Builds the dotted step name for a log, including the steps of nested schemaType calls
    /// (for example <c>outer.inner</c>).
    /// </summary>
    private static string? GetStepName(WorkflowLog log)
    {
        if (log.Inner is not null && log.Step is not null)
            return $"{log.Step.Name}.{GetStepName(log.Inner)}";

        return log.Step?.Name;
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

/// <summary>
/// The workflows that currently host an active AI turn, outermost first. The AI workflow node
/// records its hosting workflow before it opens a turn; the chain is copied into nested workflow
/// contexts, so the runtime can tell whether a tool would re-enter an already active workflow and
/// bound recursive AI tools.
/// </summary>
internal sealed class AIWorkflowCallChain
{
    /// <summary>Creates a chain that appends <paramref name="workflow"/> to <paramref name="previous"/>.</summary>
    public AIWorkflowCallChain(AIWorkflowCallChain? previous, string? workflow)
    {
        string[] inherited = previous?.Workflows.ToArray() ?? [];
        if (string.IsNullOrWhiteSpace(workflow))
        {
            Workflows = inherited;
            return;
        }

        string[] next = new string[inherited.Length + 1];
        Array.Copy(inherited, next, inherited.Length);
        next[^1] = workflow.Trim();
        Workflows = next;
    }

    /// <summary>The workflow names, outermost first.</summary>
    public IReadOnlyList<string> Workflows { get; }

    /// <summary>Counts how many active calls of <paramref name="workflow"/> the chain contains.</summary>
    public int Count(string workflow)
    {
        int count = 0;
        foreach (string name in Workflows)
        {
            if (name.Equals(workflow, StringComparison.OrdinalIgnoreCase))
                count++;
        }

        return count;
    }

    /// <summary>Whether the chain already contains the given workflow.</summary>
    public bool Contains(string workflow) => Count(workflow) > 0;
}

/// <summary>Sanitizes a schemaType name into a model tool name.</summary>
internal static class ToolName
{
    public static string From(string name)
    {
        string source = string.IsNullOrWhiteSpace(name) ? "schemaType" : name.Trim();
        char[] chars = new char[Math.Min(source.Length, 64)];
        for (int index = 0; index < chars.Length; index++)
        {
            char ch = source[index];
            chars[index] = char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_';
        }

        string result = new string(chars).Trim('_');
        if (result.Length == 0) result = "schemaType";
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
/// The runtime request shared by the chat assistant and the AI schemaType node.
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

    /// <summary>SchemaType type names exposed to the model as tools.</summary>
    public IReadOnlyList<string> ToolWorkflows { get; init; } = [];

    /// <summary>
    /// When true, the built-in public tools and the host configured public tools are not loaded;
    /// only <see cref="ToolWorkflows"/> are exposed to the model.
    /// </summary>
    public bool NoPublicTool { get; init; }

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

    /// <summary>The tool (schemaType) names invoked in order.</summary>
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

/// <summary>A schemaType tool started. <paramref name="Arguments"/> holds the model supplied request.</summary>
public sealed record AIChatRuntimeToolStarted(string Tool, string? Workflow, JsonNode? Arguments = null) : AIChatRuntimeUpdate;

/// <summary>A schemaType tool completed and produced its payload.</summary>
public sealed record AIChatRuntimeToolCompleted(string Tool, JsonNode? Output, string? Error) : AIChatRuntimeUpdate;

/// <summary>
/// One log emitted by a schemaType tool while it runs. <paramref name="Step"/> is null for the
/// schemaType level log and dotted for nested calls. <paramref name="Log"/> keeps the raw workflow
/// log so a workflow node can forward it as a nested step log.
/// </summary>
public sealed record AIChatRuntimeWorkflowLog(
    string Tool,
    string Workflow,
    Guid WorkflowId,
    string? Step,
    WorkflowStatus Status,
    JsonNode? Message,
    JsonNode? Payload,
    WorkflowLog? Log = null) : AIChatRuntimeUpdate;

/// <summary>The final result of the turn.</summary>
public sealed record AIChatRuntimeCompleted(AIChatRuntimeResult Result) : AIChatRuntimeUpdate;
