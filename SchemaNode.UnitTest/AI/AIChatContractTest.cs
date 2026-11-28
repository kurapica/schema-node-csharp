using Microsoft.Extensions.DependencyInjection;
using SchemaNode.AI;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;

namespace SchemaNode.UnitTest.AI;

/// <summary>
/// Tests for the transport agnostic <see cref="IAIChat"/> contract and its local implementation.
/// No live model is contacted.
/// </summary>
[TestClass]
public class AIChatContractTest : Base.AppTestBase
{
    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);

        services.AddSchemaChat(options =>
        {
            options.Provider = SchemaChatProvider.Mock;
            options.ModelId = "mock";
            options.MaxIterationsPerRequest = 6;
            options.RequestTimeoutSeconds = 30;
        });
    }

    private static async Task<AIChatResult> RunAsync(IAIChat chat, AIChatRequest request)
    {
        AIChatResult? result = null;
        await foreach (AIChatUpdate update in chat.ChatAsync(request))
        {
            if (update is AIChatCompleted completed)
                result = completed.Result;
        }

        Assert.IsNotNull(result, "The chat client did not produce a completed result.");
        return result!;
    }

    [TestMethod]
    public async Task LocalChat_MockProvider_ReturnsChatText()
    {
        using IServiceScope scope = Provider.CreateScope();
        IAIChat chat = scope.ServiceProvider.GetRequiredService<IAIChat>();

        AIChatResult result = await RunAsync(chat, new AIChatRequest
        {
            UserContent = "What is a struct?",
        });

        Assert.AreEqual(AIChatResultKind.Chat, result.Kind, result.Message);
        StringAssert.Contains(result.Message, "mock provider");
    }
}
