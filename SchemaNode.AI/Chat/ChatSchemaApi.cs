using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SchemaNode.Http;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.AI.Chat;

/// <summary>
/// The non streaming schema assistant API, exposed as <c>POST /schema/chat-schema</c>.
/// <para>
/// The endpoint reuses the existing schema API protocol (locale, time zone, error handling and
/// authorization middleware). The streaming variant is <see cref="ChatSchemaStreamApi"/>, which
/// App publishes through the same protocol.
/// </para>
/// </summary>
public class ChatSchemaApi : SchemaApi<ChatSchemaRequest, ChatSchemaResponse>
{
    /// <inheritdoc />
    protected override async Task<ChatSchemaResponse?> ExecuteAsync(
        ChatSchemaRequest request, CancellationToken cancellationToken)
    {
        Logger.LogDebug("[Api]ChatSchema [Request]{request}", request);

        string owner = request.Context?.User?.Identity?.Name ?? "anonymous";
        SchemaChatService service = Services.GetRequiredService<SchemaChatService>();

        await foreach (SchemaChatUpdate update in service.ExecuteAsync(request, owner, cancellationToken))
        {
            if (update is SchemaChatCompleted completed)
                return completed.Response;
            if (update is SchemaChatFailed failed)
                return new ChatSchemaResponse
                {
                    Kind = SchemaChatResultKind.Error,
                    ErrorCode = failed.Code,
                    Message = failed.Message,
                };
        }

        return new ChatSchemaResponse
        {
            Kind = SchemaChatResultKind.Error,
            ErrorCode = "empty_response",
            Message = "The assistant returned no answer.",
        };
    }
}

/// <summary>
/// The streaming schema assistant API, exposed as <c>POST /schema/chat-schema-stream</c>.
/// <para>
/// <see cref="StreamAttribute"/> makes App dispatch the response through the unified
/// <c>ExecuteStreamAsync</c> pipeline as server sent events. This class only yields the frames;
/// the endpoint, request parsing, locale propagation, cancellation and protocol error handling are
/// owned by App, so no endpoint mapping is provided by <c>SchemaNode.AI</c>.
/// </para>
/// </summary>
[Stream]
public class ChatSchemaStreamApi : SchemaApi<ChatSchemaStreamRequest, ChatSchemaResponse>
{
    /// <inheritdoc />
    protected override async IAsyncEnumerable<string> ExecuteStreamAsync(
        ChatSchemaStreamRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!Services.GetRequiredService<SchemaChatOptions>().EnableStreaming)
        {
            // Match the previous behavior: a disabled stream behaves like an unmapped endpoint so
            // the client falls back to the non streaming API.
            if (request.Context != null)
                request.Context.Response.StatusCode = StatusCodes.Status404NotFound;
            yield break;
        }

        SchemaChatService service = Services.GetRequiredService<SchemaChatService>();
        string owner = request.Context?.User?.Identity?.Name ?? "anonymous";

        bool wroteFrame = false;
        bool cancelled = false;
        string? failure = null;

        IAsyncEnumerator<SchemaChatUpdate> enumerator =
            service.ExecuteStreamAsync(request, owner, cancellationToken).GetAsyncEnumerator(cancellationToken);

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
                    cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "[Chat] The streaming endpoint failed.");
                    failure = ex.Message;
                    break;
                }

                if (!hasNext) break;

                string? frame = CreateFrame(enumerator.Current);
                if (frame == null) continue;

                wroteFrame = true;
                yield return frame;
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        if (cancelled || failure == null) yield break;

        if (!wroteFrame)
        {
            if (request.Context != null)
            {
                request.Context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await request.Context.Response.WriteAsJsonAsync(new
                {
                    error = "agent_error",
                    message = failure,
                }, CancellationToken.None).ConfigureAwait(false);
            }
            yield break;
        }

        yield return CreateSseFrame("error",
            JsonSerializer.Serialize(new { code = "agent_error", message = failure }, SchemaChatJson.Options));
    }

    /// <summary>
    /// Converts a stream update to a server sent event frame, or null when the update is not part
    /// of the wire protocol.
    /// </summary>
    private static string? CreateFrame(SchemaChatUpdate update) => update switch
    {
        SchemaChatStarted started => CreateSseFrame("meta",
            JsonSerializer.Serialize(new { conversationId = started.ConversationId }, SchemaChatJson.Options)),
        SchemaChatTextDelta delta => CreateSseFrame("delta",
            JsonSerializer.Serialize(new { text = delta.Text }, SchemaChatJson.Options)),
        SchemaChatCompleted completed => CreateSseFrame("result",
            JsonSerializer.Serialize(completed.Response, SchemaChatJson.Options)),
        SchemaChatFailed failed => CreateSseFrame("error",
            JsonSerializer.Serialize(new { code = failed.Code, message = failed.Message }, SchemaChatJson.Options)),
        _ => null,
    };

    private static string CreateSseFrame(string name, string json)
        => $"event: {name}\ndata: {json}\n\n";
}
