using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;
using SchemaNode.AI.Protocol;
using SchemaNode.AI.Runtime;
using SchemaNode.Context;

namespace SchemaNode.AI.Service;

/// <summary>
/// Adapts the HTTP chat contract to the unified <see cref="AIChatRuntime"/>.
/// <para>
/// The service owns conversation storage and the wire result mapping. Prompt construction, the
/// model/tool loop and tool execution are handled by the runtime, so the chat assistant and the AI
/// workflow node share the same mechanism.
/// </para>
/// </summary>
public sealed class SchemaChatService
{
    private readonly SchemaContext _context;
    private readonly SchemaChatOptions _options;
    private readonly SchemaChatConversationStore _store;
    private readonly AIChatRuntime _runtime;
    private readonly IChatReducer _historyReducer;

    /// <summary>Creates the service.</summary>
    public SchemaChatService(
        SchemaContext context,
        SchemaChatOptions options,
        SchemaChatConversationStore store,
        AIChatRuntime runtime)
    {
        _context = context;
        _options = options;
        _store = store;
        _runtime = runtime;
#pragma warning disable MEAI001 // MessageCountingChatReducer is the library's history reducer.
        _historyReducer = new MessageCountingChatReducer(Math.Max(2, options.MaxHistoryMessages));
#pragma warning restore MEAI001
    }

    /// <summary>
    /// Executes one turn and streams text deltas, ending with a final completed response.
    /// </summary>
    public async IAsyncEnumerable<SchemaChatUpdate> ExecuteStreamAsync(
        ChatSchemaRequest request,
        string owner,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (SchemaChatUpdate update in RunAsync(request, owner, stream: true, cancellationToken))
            yield return update;
    }

    /// <summary>
    /// Executes one turn without streaming and returns the final completed response.
    /// </summary>
    public async IAsyncEnumerable<SchemaChatUpdate> ExecuteAsync(
        ChatSchemaRequest request,
        string owner,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (SchemaChatUpdate update in RunAsync(request, owner, stream: false, cancellationToken))
            yield return update;
    }

    private async IAsyncEnumerable<SchemaChatUpdate> RunAsync(
        ChatSchemaRequest request,
        string owner,
        bool stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string conversationId = SchemaChatConversationStore.IsValidId(request.ConversationId)
            ? request.ConversationId!
            : SchemaChatConversationStore.NewId();

        yield return new SchemaChatStarted(conversationId);

        string message = request.Message?.Trim() ?? string.Empty;
        if (message.Length == 0)
        {
            yield return new SchemaChatCompleted(BuildError(conversationId, "invalid_request", "The message is required."));
            yield break;
        }

        if (message.Length > Math.Max(1, _options.MaxMessageChars))
        {
            yield return new SchemaChatCompleted(BuildError(conversationId, "invalid_request",
                $"The message exceeds the {_options.MaxMessageChars} character limit."));
            yield break;
        }

        List<AIChatTurn> history = [];
        if (request.History is { Length: > 0 } && string.IsNullOrWhiteSpace(request.ConversationId))
            history.AddRange(request.History);

        IReadOnlyList<ChatMessage> stored = (await _historyReducer
            .ReduceAsync(_store.Get(owner, conversationId), cancellationToken)
            .ConfigureAwait(false)).ToList();
        foreach (ChatMessage messageItem in stored)
        {
            string text = messageItem.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text)) continue;
            AIChatRole role = messageItem.Role == ChatRole.Assistant
                ? AIChatRole.Assistant
                : messageItem.Role == ChatRole.System
                    ? AIChatRole.System
                    : AIChatRole.User;
            history.Add(new AIChatTurn(role, text));
        }

        _store.Append(owner, conversationId, new ChatMessage(ChatRole.User, message));

        AIChatRuntimeRequest runtimeRequest = new()
        {
            Instruction = message,
            SystemInstruction = request.SystemContent,
            History = history,
            // The runtime merges these with the public SchemaChatOptions.ToolWorkflows.
            ToolWorkflows = request.ToolWorkflows ?? [],
            NoPublicTool = request.NoPublicTool,
            ModelId = request.ModelId,
            Temperature = request.Temperature,
            MaxOutputTokens = request.MaxTokens,
            TimeoutSeconds = request.TimeoutSeconds,
        };

        AIChatRuntimeResult? result = null;
        if (stream)
        {
            await foreach (AIChatRuntimeUpdate update in _runtime
                .StreamAsync(_context, runtimeRequest, cancellationToken)
                .ConfigureAwait(false))
            {
                if (update is AIChatRuntimeDelta delta)
                {
                    yield return new SchemaChatTextDelta(delta.Text);
                }
                else if (update is AIChatRuntimeWorkflowLog workflowLog)
                {
                    yield return new SchemaChatWorkflowLog(
                        workflowLog.Tool,
                        workflowLog.Workflow,
                        workflowLog.WorkflowId,
                        workflowLog.Step,
                        workflowLog.Status.ToString(),
                        workflowLog.Message,
                        workflowLog.Payload);
                }
                else if (update is AIChatRuntimeCompleted completed)
                {
                    result = completed.Result;
                }
            }
        }
        else
        {
            result = await _runtime.CompleteAsync(_context, runtimeRequest, cancellationToken)
                .ConfigureAwait(false);
        }

        if (result is null)
        {
            yield return new SchemaChatCompleted(BuildError(conversationId, "empty_response",
                "The assistant returned no answer."));
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(result.ErrorCode))
        {
            yield return new SchemaChatCompleted(BuildError(conversationId, result.ErrorCode!,
                result.ErrorMessage ?? "The assistant failed."));
            yield break;
        }

        string answer = result.Text.Trim();
        if (answer.Length == 0)
        {
            bool toolFailed = result.ToolErrors.Length > 0;
            yield return new SchemaChatCompleted(BuildError(
                conversationId,
                toolFailed ? "tool_error" : "empty_response",
                toolFailed
                    ? string.Join("; ", result.ToolErrors)
                    : "The assistant returned no answer."));
            yield break;
        }

        _store.Append(owner, conversationId, new ChatMessage(ChatRole.Assistant, answer));

        yield return new SchemaChatCompleted(new ChatSchemaResponse
        {
            ConversationId = conversationId,
            Kind = SchemaChatResultKind.Chat,
            Message = answer,
            ToolCalls = result.ToolCalls.Length > 0 ? result.ToolCalls : null,
        });
    }

    private static ChatSchemaResponse BuildError(string conversationId, string code, string message) => new()
    {
        ConversationId = conversationId,
        Kind = SchemaChatResultKind.Error,
        ErrorCode = code,
        Message = message,
    };
}
