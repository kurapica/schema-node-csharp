namespace SchemaNode.AI.Contract;

/// <summary>
/// The transport agnostic AI chat contract.
/// <para>
/// A local host resolves an in-process implementation; a remote host can satisfy the same contract
/// with an HTTP client. Callers only deal with conversation content and the final structured
/// result, never with a provider SDK type.
/// </para>
/// </summary>
public interface IAIChat
{
    /// <summary>
    /// Runs one conversation turn and streams the assistant updates, ending with
    /// <see cref="AIChatCompleted"/> when the turn produced a result.
    /// </summary>
    /// <param name="request">The turn request.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    IAsyncEnumerable<AIChatUpdate> ChatAsync(AIChatRequest request, CancellationToken cancellationToken = default);
}

/// <summary>The role of a conversation turn.</summary>
public enum AIChatRole
{
    /// <summary>A system instruction.</summary>
    System,

    /// <summary>A user turn.</summary>
    User,

    /// <summary>An assistant turn.</summary>
    Assistant,
}

/// <summary>One conversation turn supplied by the caller.</summary>
public sealed record AIChatTurn(AIChatRole Role, string Content);

/// <summary>The per-turn generation knobs. Null values fall back to host configuration.</summary>
public sealed class AIChatGenerationOptions
{
    /// <summary>The model identifier.</summary>
    public string? Model { get; init; }

    /// <summary>The sampling temperature.</summary>
    public float? Temperature { get; init; }

    /// <summary>The maximum number of output tokens.</summary>
    public int? MaxTokens { get; init; }

    /// <summary>The timeout in seconds for the turn.</summary>
    public int? TimeoutSeconds { get; init; }
}

/// <summary>One conversation turn going in.</summary>
public sealed class AIChatRequest
{
    /// <summary>The user message.</summary>
    public string UserContent { get; init; } = string.Empty;

    /// <summary>An optional extra system instruction appended to the built prompt.</summary>
    public string? SystemContent { get; init; }

    /// <summary>The conversation identifier returned by a previous turn.</summary>
    public string? ConversationId { get; init; }

    /// <summary>
    /// Optional turns for a stateless caller. Used only when no conversation identifier is supplied.
    /// </summary>
    public IReadOnlyList<AIChatTurn> History { get; init; } = [];

    /// <summary>The per-turn generation knobs.</summary>
    public AIChatGenerationOptions Options { get; init; } = new();

    /// <summary>
    /// Additional workflow type names exposed as tools for this turn. They are merged with the
    /// public tool workflows configured by the host and duplicates are removed.
    /// </summary>
    public IReadOnlyList<string> ToolWorkflows { get; init; } = [];

    /// <summary>
    /// When set, the built-in public tools and the host configured
    /// <c>SchemaChatOptions.ToolWorkflows</c> are skipped; only <see cref="ToolWorkflows"/> requested
    /// by the caller are exposed to the model.
    /// </summary>
    public bool NoPublicTool { get; init; }

    /// <summary>The UI locale used for localized assistant text.</summary>
    public string? Locale { get; init; }

    /// <summary>Whether text deltas should be streamed. Implementations may ignore this flag.</summary>
    public bool Stream { get; init; }
}

/// <summary>The kind of result returned by the assistant.</summary>
public enum AIChatResultKind
{
    /// <summary>A plain natural language answer.</summary>
    Chat,

    /// <summary>The assistant could not complete the request.</summary>
    Error,
}

/// <summary>One conversation turn going out.</summary>
public sealed class AIChatResult
{
    /// <summary>The conversation identifier to send with the next turn.</summary>
    public string ConversationId { get; init; } = string.Empty;

    /// <summary>The result kind.</summary>
    public AIChatResultKind Kind { get; init; }

    /// <summary>The natural language answer.</summary>
    public string? Message { get; init; }

    /// <summary>The tools invoked by the assistant (names only).</summary>
    public string[] ToolCalls { get; init; } = [];

    /// <summary>The error code for <see cref="AIChatResultKind.Error"/>.</summary>
    public string? ErrorCode { get; init; }
}

/// <summary>A streaming update produced by the assistant.</summary>
public abstract record AIChatUpdate;

/// <summary>The conversation was resolved.</summary>
public sealed record AIChatStarted(string ConversationId) : AIChatUpdate;

/// <summary>A chunk of streamed assistant text.</summary>
public sealed record AIChatDelta(string Text) : AIChatUpdate;

/// <summary>
/// One log emitted by a workflow tool while it runs. It is streamed only when
/// <see cref="AIChatRequest.Stream"/> is on; the status is the Core workflow status name
/// (<c>Waiting</c> / <c>Running</c> / <c>Done</c> / <c>Error</c> / <c>Terminated</c>).
/// </summary>
/// <param name="Tool">The model side tool name used to invoke the workflow.</param>
/// <param name="Workflow">The full name of the workflow type.</param>
/// <param name="WorkflowId">The workflow call identifier; every tool call gets its own.</param>
/// <param name="Step">The step the log belongs to; null for a workflow level log.</param>
/// <param name="Status">The step status.</param>
/// <param name="Message">The intermediate message written by the workflow, when it carries one.</param>
/// <param name="Payload">The payload carried by the log, when it carries one.</param>
public sealed record AIChatWorkflowLog(
    string Tool,
    string Workflow,
    string WorkflowId,
    string? Step,
    string Status,
    System.Text.Json.Nodes.JsonNode? Message,
    System.Text.Json.Nodes.JsonNode? Payload) : AIChatUpdate;

/// <summary>The final assistant result.</summary>
public sealed record AIChatCompleted(AIChatResult Result) : AIChatUpdate;

/// <summary>The assistant failed before producing a result.</summary>
public sealed record AIChatFailed(string Code, string Message) : AIChatUpdate;
