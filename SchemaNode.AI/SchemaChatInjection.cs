using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;
using SchemaNode.AI.Provider;
using SchemaNode.AI.Contract;
using SchemaNode.AI.Options;
using SchemaNode.AI.Runtime;
using SchemaNode.AI.Service;
using SchemaNode.AI.Workflow;
using SchemaNode.Http;

namespace SchemaNode.AI;

/// <summary>
/// Dependency-injection extensions for the schema assistant of <c>SchemaNode.AI</c>.
/// </summary>
public static class SchemaNodeChatInjection
{
    /// <summary>
    /// Registers the schema assistant services, enables the <c>ai_chat</c> feature and adds the
    /// <c>SchemaNode.AI</c> assembly to API discovery. HTTP exposure is owned by the host: call
    /// <c>UseSchemaApis</c> to publish every discovered API. The streaming chat API is declared with
    /// <c>StreamAttribute</c>, so App dispatches it through the unified streaming pipeline.
    /// <para>
    /// Call this <b>before</b> <c>PrepareSchemaRuntime</c> so the AI assembly is part of the
    /// provider and API scan.
    /// </para>
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">
    /// Optional configuration, typically bound from <c>appsettings.json</c>:
    /// <code>opts => configuration.GetSection(SchemaChatOptions.SectionName).Bind(opts)</code>
    /// </param>
    public static IServiceCollection AddSchemaChat(
        this IServiceCollection services,
        Action<SchemaChatOptions>? configure = null)
    {
        var options = new SchemaChatOptions();
        configure?.Invoke(options);
        services.TryAddSingleton(options);

        services.AddSingleton<SchemaChatConversationStore>();
        services.AddScoped<SchemaChatService>();
        services.TryAddScoped<AIChatRuntime>(static serviceProvider => new AIChatRuntime(
            serviceProvider.GetRequiredService<SchemaChatOptions>(),
            serviceProvider.GetRequiredService<IChatClient>(),
            serviceProvider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance,
            serviceProvider.GetService<ILogger<AIChatRuntime>>() ?? NullLogger<AIChatRuntime>.Instance));

        // Allow tests or hosts to provide their own IChatClient; otherwise build the provider
        // specific client lazily. The provider is not contacted until the first chat request.
        services.TryAddSingleton<IChatClient>(serviceProvider =>
            CreateClient(serviceProvider.GetRequiredService<SchemaChatOptions>()));

        // The default in-process implementation shares the unified runtime with the HTTP APIs.
        services.TryAddScoped<IAIChat, LocalAIChat>();

        // The feature gate and the registry share one source, so in-process hosts (WPF local mode)
        // answer the same question as HTTP hosts reading ProtocolApi.EnableFeatures.
        Http.Service.EnableFeature(Utility.Constant.AI_CHAT_FEATURE);
        services.TryAddSingleton<ISchemaFeatures, SchemaFeatures>();

        // The AI workflow node shares the same options and chat client; register its assembly so
        // the workflow engine discovers system.workflow.ai.node in every host.
        return services.AddSchemaAiWorkflow();
    }

    /// <summary>
    /// Creates the single chat client configured by <see cref="SchemaChatOptions"/>. Both the
    /// schema assistant and the AI workflow node consume this client.
    /// </summary>
    public static IChatClient CreateClient(SchemaChatOptions options)
    {
        switch (options.Provider)
        {
            case SchemaChatProvider.OpenAI:
            {
                if (string.IsNullOrWhiteSpace(options.ApiKey))
                    throw new InvalidOperationException(
                        $"SchemaChat is not configured: {SchemaChatOptions.SectionName}:ApiKey is required for the OpenAI provider.");

                OpenAIClient client = string.IsNullOrWhiteSpace(options.Endpoint)
                    ? new OpenAIClient(new ApiKeyCredential(options.ApiKey))
                    : new OpenAIClient(new ApiKeyCredential(options.ApiKey),
                        new OpenAIClientOptions { Endpoint = new Uri(options.Endpoint) });

                return client.GetChatClient(options.ModelId).AsIChatClient();
            }

            case SchemaChatProvider.DeepSeek:
            {
                if (string.IsNullOrWhiteSpace(options.ApiKey))
                    throw new InvalidOperationException(
                        $"SchemaChat is not configured: {SchemaChatOptions.SectionName}:ApiKey is required for the DeepSeek provider.");

                string baseUrl = string.IsNullOrWhiteSpace(options.Endpoint)
                    ? "https://api.deepseek.com"
                    : options.Endpoint.TrimEnd('/');
                if (!baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                    baseUrl += "/v1";

                OpenAIClient client = new(
                    new ApiKeyCredential(options.ApiKey),
                    new OpenAIClientOptions { Endpoint = new Uri(baseUrl) });

                return client.GetChatClient(options.ModelId).AsIChatClient();
            }

            case SchemaChatProvider.AzureOpenAI:
            {
                if (string.IsNullOrWhiteSpace(options.Endpoint) || string.IsNullOrWhiteSpace(options.ApiKey))
                    throw new InvalidOperationException(
                        $"SchemaChat is not configured: {SchemaChatOptions.SectionName}:Endpoint and :ApiKey are required for the Azure OpenAI provider.");

                AzureOpenAIClient client = new(
                    new Uri(options.Endpoint),
                    new ApiKeyCredential(options.ApiKey));

                return client.GetChatClient(options.DeploymentName ?? options.ModelId).AsIChatClient();
            }

            case SchemaChatProvider.Mock:
                return new MockChatClient();

            case SchemaChatProvider.Ollama:
            {
                string baseUrl = string.IsNullOrWhiteSpace(options.Endpoint)
                    ? "http://localhost:11434"
                    : options.Endpoint.TrimEnd('/');
                if (!baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                    baseUrl += "/v1";

                // Ollama ignores the API key but the OpenAI SDK requires a non empty credential.
                OpenAIClientOptions clientOptions = new() { Endpoint = new Uri(baseUrl) };
                if (options.DisableThinking)
                {
                    // Ollama maps reasoning_effort=none to think:false. qwen3 otherwise spends the
                    // output budget on reasoning and can return empty content.
                    clientOptions.Transport = new HttpClientPipelineTransport(
                        new HttpClient(new OllamaThinkingHandler(new SocketsHttpHandler())));
                }

                OpenAIClient client = new(new ApiKeyCredential("ollama"), clientOptions);

                return client.GetChatClient(options.ModelId).AsIChatClient();
            }

            default:
                throw new InvalidOperationException($"Unsupported schema chat provider: {options.Provider}");
        }
    }
}
