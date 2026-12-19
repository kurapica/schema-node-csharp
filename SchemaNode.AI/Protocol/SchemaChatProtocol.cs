using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using SchemaNode.AI.Contract;
using SchemaNode.Http;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.AI.Protocol;

/// <summary>
/// The kind of result returned by the assistant.
/// </summary>
public enum SchemaChatResultKind
{
    /// <summary>A plain natural language answer.</summary>
    Chat,

    /// <summary>The assistant could not complete the request (model or tool error).</summary>
    Error,
}

/// <summary>
/// The request for <c>POST /schema/chat-schema-stream</c>.
/// </summary>
public class ChatSchemaRequest : SchemaApiRequest
{
    /// <summary>The natural language message from the user.</summary>
    [Required]
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// The conversation identifier returned by a previous response. Omit it to start a new
    /// conversation.
    /// </summary>
    public string? ConversationId { get; set; }

    /// <summary>An optional extra system instruction appended to the built prompt.</summary>
    public string? SystemContent { get; set; }

    /// <summary>
    /// Additional workflow type names exposed as tools for this conversation. They are merged with
    /// the public <c>SchemaChatOptions.ToolWorkflows</c> list and duplicates are removed.
    /// </summary>
    public string[]? ToolWorkflows { get; set; }

    /// <summary>
    /// When set, the built-in public tools and the host configured
    /// <c>SchemaChatOptions.ToolWorkflows</c> are skipped; only <see cref="ToolWorkflows"/> are used.
    /// </summary>
    public bool NoPublicTool { get; set; }

    /// <summary>Optional turns for a stateless caller. Only used when no conversation identifier is set.</summary>
    public AIChatTurn[]? History { get; set; }

    /// <summary>Overrides the configured model for this turn.</summary>
    public string? ModelId { get; set; }

    /// <summary>Overrides the configured sampling temperature for this turn.</summary>
    public float? Temperature { get; set; }

    /// <summary>Overrides the configured maximum output tokens for this turn.</summary>
    public int? MaxTokens { get; set; }

    /// <summary>Overrides the configured turn timeout for this turn.</summary>
    public int? TimeoutSeconds { get; set; }
}

/// <summary>
/// The request for <c>POST /schema/chat-schema-stream</c>. It carries the same fields as
/// <see cref="ChatSchemaRequest"/>; the type name makes App publish the streaming endpoint.
/// </summary>
public class ChatSchemaStreamRequest : ChatSchemaRequest;

/// <summary>
/// The response of the schema assistant.
/// </summary>
public class ChatSchemaResponse : SchemaApiResponse
{
    /// <summary>The conversation identifier to send with the next message.</summary>
    public string ConversationId { get; set; } = string.Empty;

    /// <summary>The result kind.</summary>
    public SchemaChatResultKind Kind { get; set; }

    /// <summary>The natural language answer of the assistant.</summary>
    public string? Message { get; set; }

    /// <summary>The error code for <see cref="SchemaChatResultKind.Error"/>.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>The workflow tools invoked by the assistant (names only, no raw payload).</summary>
    public string[]? ToolCalls { get; set; }
}

/// <summary>
/// A streaming update produced by the assistant.
/// </summary>
public abstract record SchemaChatUpdate;

/// <summary>The conversation was resolved; carries the identifier for the client.</summary>
public sealed record SchemaChatStarted(string ConversationId) : SchemaChatUpdate;

/// <summary>A chunk of streamed assistant text.</summary>
public sealed record SchemaChatTextDelta(string Text) : SchemaChatUpdate;

/// <summary>
/// One log emitted by a workflow tool while it runs. <see cref="Step"/> is null for the workflow
/// level log and dotted for nested workflow calls.
/// </summary>
public sealed record SchemaChatWorkflowLog(
    string Tool,
    string Workflow,
    Guid WorkflowId,
    string? Step,
    string Status,
    JsonNode? Message,
    JsonNode? Payload) : SchemaChatUpdate;

/// <summary>The final assistant response.</summary>
public sealed record SchemaChatCompleted(ChatSchemaResponse Response) : SchemaChatUpdate;

/// <summary>The assistant failed before producing a response.</summary>
public sealed record SchemaChatFailed(string Code, string Message) : SchemaChatUpdate;
