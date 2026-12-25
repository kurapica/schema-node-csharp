using SchemaNode.AI.Contract;
using SchemaNode.AI.Service;

namespace SchemaNode.AI.Protocol;

/// <summary>
/// Maps between the transport agnostic <see cref="IAIChat"/> contract and the chat wire protocol.
/// Prompt assembly stays in <see cref="SchemaChatService"/>; this mapper only moves data.
/// </summary>
internal static class AIChatMapper
{
    /// <summary>Converts a contract request into the wire request.</summary>
    public static ChatSchemaRequest ToWire(AIChatRequest request)
    {
        return new ChatSchemaRequest
        {
            Message = request.UserContent,
            ConversationId = request.ConversationId,
            Locale = request.Locale,
            SystemContent = request.SystemContent,
            ToolWorkflows = request.ToolWorkflows.Count == 0 ? null : request.ToolWorkflows.ToArray(),
            NoPublicTool = request.NoPublicTool,
            History = request.History.Count == 0 ? null : request.History.ToArray(),
            ModelId = request.Options.Model,
            Temperature = request.Options.Temperature,
            MaxTokens = request.Options.MaxTokens,
            TimeoutSeconds = request.Options.TimeoutSeconds,
        };
    }

    /// <summary>Converts a wire response into the contract result.</summary>
    public static AIChatResult ToResult(ChatSchemaResponse response)
    {
        return new AIChatResult
        {
            ConversationId = response.ConversationId,
            Kind = response.Kind == SchemaChatResultKind.Error
                ? AIChatResultKind.Error
                : AIChatResultKind.Chat,
            Message = response.Message,
            ToolCalls = response.ToolCalls ?? [],
            ErrorCode = response.ErrorCode,
        };
    }
}
