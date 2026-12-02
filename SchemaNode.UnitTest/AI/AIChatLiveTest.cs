using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SchemaNode.AI;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;

namespace SchemaNode.UnitTest.AI;

/// <summary>
/// Opt-in live run against a local Ollama server. It is skipped unless
/// <c>SCHEMA_CHAT_LIVE=1</c>, so the default unit test run never contacts a model.
/// <para>
/// Configuration environment variables: <c>SCHEMA_CHAT_LIVE</c>, <c>SCHEMA_CHAT_MODEL</c>,
/// <c>SCHEMA_CHAT_ENDPOINT</c>, <c>SCHEMA_CHAT_TIMEOUT_SECONDS</c>, <c>SCHEMA_CHAT_MAX_TOKENS</c>.
/// </para>
/// </summary>
[TestClass]
public class AIChatLiveTest : Base.AppTestBase
{
    private static bool LiveEnabled => Environment.GetEnvironmentVariable("SCHEMA_CHAT_LIVE") == "1";

    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);

        services.AddSchemaChat(options =>
        {
            options.Provider = LiveEnabled ? SchemaChatProvider.Ollama : SchemaChatProvider.Mock;
            options.ModelId = Environment.GetEnvironmentVariable("SCHEMA_CHAT_MODEL") ?? "qwen3:8b";
            options.Endpoint = Environment.GetEnvironmentVariable("SCHEMA_CHAT_ENDPOINT") ?? "http://localhost:11434";
            options.MaxIterationsPerRequest = 10;
            options.RequestTimeoutSeconds = int.TryParse(
                Environment.GetEnvironmentVariable("SCHEMA_CHAT_TIMEOUT_SECONDS"), out int timeout) ? timeout : 300;
            options.MaxOutputTokens = int.TryParse(
                Environment.GetEnvironmentVariable("SCHEMA_CHAT_MAX_TOKENS"), out int maxTokens) ? maxTokens : 2048;
            options.DisableThinking = true;
        });
    }

    [TestMethod]
    public async Task Live_Ollama_AnswersPlainChat()
    {
        if (!LiveEnabled)
        {
            Assert.Inconclusive(
                "Live model run is opt-in. Set SCHEMA_CHAT_LIVE=1 (with a running Ollama server) to execute it.");
            return;
        }

        const string userMessage =
            "In one short paragraph, explain what a SchemaNode struct type is.";

        using IServiceScope scope = Provider.CreateScope();
        IAIChat chat = scope.ServiceProvider.GetRequiredService<IAIChat>();

        StringBuilder streamedText = new();
        AIChatResult? result = null;
        Stopwatch stopwatch = Stopwatch.StartNew();

        await foreach (AIChatUpdate update in chat.ChatAsync(new AIChatRequest
        {
            UserContent = userMessage,
            Options = new AIChatGenerationOptions(),
            Stream = true,
        }))
        {
            switch (update)
            {
                case AIChatStarted started:
                    Console.WriteLine($"=== STARTED conversation={started.ConversationId} ===");
                    break;
                case AIChatDelta delta:
                    streamedText.Append(delta.Text);
                    break;
            }
            if (update is AIChatCompleted completed)
                result = completed.Result;
            if (update is AIChatFailed failed)
                Console.WriteLine($"=== FAILED {failed.Code}: {failed.Message} ===");
        }

        stopwatch.Stop();

        Console.WriteLine();
        Console.WriteLine("=== RAW ASSISTANT TEXT (STREAMED) ===");
        Console.WriteLine(streamedText.ToString());
        Console.WriteLine();
        Console.WriteLine("=== FINAL RESULT ===");
        Console.WriteLine($"kind={result?.Kind}");
        Console.WriteLine($"message={result?.Message}");
        Console.WriteLine($"toolCalls={string.Join(", ", result?.ToolCalls ?? [])}");
        Console.WriteLine($"errorCode={result?.ErrorCode}");
        Console.WriteLine($"=== ELAPSED {stopwatch.Elapsed.TotalSeconds:F1}s ===");

        Assert.IsNotNull(result, "The live run did not produce a completed result.");
        Assert.AreEqual(AIChatResultKind.Chat, result!.Kind,
            $"The live model did not answer. Message: {result.Message} Code: {result.ErrorCode}");
        Assert.IsNotEmpty(result.Message ?? string.Empty);
    }
}
