using Microsoft.Extensions.AI;
using SchemaNode.AI.Options;

namespace SchemaNode.AI.Provider;

/// <summary>
/// The deterministic chat client used by <see cref="SchemaChatProvider.Mock"/>.
/// It never contacts a provider and always answers with plain text, so hosts and tests can exercise
/// the unified runtime without external services.
/// </summary>
public sealed class MockChatClient : IChatClient
{
    private const string Answer =
        "The mock provider is active. No model is configured, so the assistant only echoes this notice.";

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Answer)));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate(ChatRole.Assistant, Answer);
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceType == typeof(IChatClient) ? this : null;

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
