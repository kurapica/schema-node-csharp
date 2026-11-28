using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using SchemaNode.AI;
using SchemaNode.AI.Options;
using SchemaNode.AI.Protocol;
using SchemaNode.AI.Runtime;
using SchemaNode.AI.Service;

namespace SchemaNode.UnitTest.AI;

/// <summary>
/// Tests for the chat adapter on top of the unified <see cref="AIChatRuntime"/>. A scripted
/// <see cref="IChatClient"/> replaces the real model; workflow tools are not required here.
/// </summary>
[TestClass]
public class SchemaChatServiceTest : Base.AppTestBase
{
    private FakeChatClient _client = null!;

    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);

        _client = new FakeChatClient();
        services.AddSingleton<IChatClient>(_client);
        services.AddSchemaChat(options =>
        {
            options.Provider = SchemaChatProvider.Ollama;
            options.ModelId = "fake-model";
            options.MaxIterationsPerRequest = 6;
            options.RequestTimeoutSeconds = 30;
        });
    }

    private SchemaChatService CreateService()
    {
        IServiceScope scope = Provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<SchemaChatService>();
    }

    private static async Task<ChatSchemaResponse> RunAsync(SchemaChatService service, ChatSchemaRequest request)
    {
        await foreach (SchemaChatUpdate update in service.ExecuteAsync(request, "tester"))
        {
            if (update is SchemaChatCompleted completed)
                return completed.Response;
        }

        Assert.Fail("The service did not produce a completed response.");
        return null!;
    }

    [TestMethod]
    public async Task PlainChat_ReturnsChatResult()
    {
        _client.SetText("A struct groups named fields with value types.");

        ChatSchemaResponse response = await RunAsync(CreateService(), new ChatSchemaRequest
        {
            Message = "What is a struct?",
        });

        Assert.AreEqual(SchemaChatResultKind.Chat, response.Kind);
        StringAssert.Contains(response.Message, "groups named fields");
        Assert.IsFalse(string.IsNullOrWhiteSpace(response.ConversationId));
        Assert.AreEqual(0, (response.ToolCalls ?? []).Length);
    }

    [TestMethod]
    public async Task EmptyAnswer_IsReportedAsError()
    {
        _client.SetText(string.Empty);

        ChatSchemaResponse response = await RunAsync(CreateService(), new ChatSchemaRequest
        {
            Message = "Say nothing.",
        });

        Assert.AreEqual(SchemaChatResultKind.Error, response.Kind);
        Assert.AreEqual("empty_response", response.ErrorCode);
    }

    [TestMethod]
    public async Task ConversationHistory_IsReusedAcrossRequests()
    {
        _client.SetText("first answer");

        ChatSchemaResponse first = await RunAsync(CreateService(), new ChatSchemaRequest
        {
            Message = "first question",
        });

        _client.SetText("second answer");
        _client.CaptureRequests = true;

        ChatSchemaResponse second = await RunAsync(CreateService(), new ChatSchemaRequest
        {
            Message = "second question",
            ConversationId = first.ConversationId,
        });

        Assert.AreEqual(first.ConversationId, second.ConversationId);
        Assert.IsTrue(_client.Requests.Count > 0);
        List<ChatMessage> messages = _client.Requests[^1].ToList();
        Assert.IsTrue(messages.Any(message => message.Role == ChatRole.User && message.Text == "first question"));
        Assert.IsTrue(messages.Any(message => message.Role == ChatRole.Assistant && message.Text == "first answer"));
        Assert.IsTrue(messages.Any(message => message.Role == ChatRole.User && message.Text == "second question"));
    }

    [TestMethod]
    public async Task Streaming_EmitsTextDeltas_AndFinalResponse()
    {
        _client.SetStreamingText(["Hello ", "from ", "the assistant."]);

        List<SchemaChatUpdate> updates = [];
        await foreach (SchemaChatUpdate update in CreateService().ExecuteStreamAsync(new ChatSchemaRequest
        {
            Message = "Say hello.",
        }, "tester"))
        {
            updates.Add(update);
        }

        Assert.IsTrue(updates[0] is SchemaChatStarted);
        string text = string.Concat(updates.OfType<SchemaChatTextDelta>().Select(delta => delta.Text));
        StringAssert.Contains(text, "Hello from the assistant.");
        ChatSchemaResponse response = updates.OfType<SchemaChatCompleted>().Single().Response;
        Assert.AreEqual(SchemaChatResultKind.Chat, response.Kind);
        StringAssert.Contains(response.Message, "Hello from the assistant.");
    }

    /// <summary>A scripted chat client that answers with text, streaming or not.</summary>
    private sealed class FakeChatClient : IChatClient
    {
        private string _text = "fallback answer";
        private string[]? _streamingText;

        public bool CaptureRequests { get; set; }
        public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

        public void SetText(string text)
        {
            _text = text;
            _streamingText = null;
        }

        public void SetStreamingText(string[] parts)
        {
            _streamingText = parts;
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ChatMessage> list = messages.ToList();
            if (CaptureRequests) Requests.Add(list);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _text)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            IReadOnlyList<ChatMessage> list = messages.ToList();
            if (CaptureRequests) Requests.Add(list);
            foreach (string part in _streamingText ?? ["fallback ", "answer"])
                yield return new ChatResponseUpdate(ChatRole.Assistant, part);
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
