using System.Reflection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SchemaNode.AI.Options;
using SchemaNode.AI.Runtime;
using SchemaNode.Service;

namespace SchemaNode.AI.Workflow;

/// <summary>
/// Dependency-injection registration for the AI workflow node.
/// </summary>
public static class SchemaNodeAIWorkflowInjection
{
    /// <summary>
    /// Registers the AI workflow node assembly (so the workflow engine discovers
    /// <c>system.workflow.aigenerate</c>) and the shared chat client. <see cref="SchemaNodeChatInjection.AddSchemaChat"/>
    /// calls this automatically; a host that only runs workflows can call it directly.
    /// </summary>
    public static IServiceCollection AddSchemaAiWorkflow(
        this IServiceCollection services,
        Action<SchemaChatOptions>? configure = null)
    {
        var options = new SchemaChatOptions();
        configure?.Invoke(options);
        services.TryAddSingleton(options);

        services.TryAddSingleton<IChatClient>(serviceProvider =>
            SchemaNodeChatInjection.CreateClient(serviceProvider.GetRequiredService<SchemaChatOptions>()));

        services.TryAddScoped<AIChatRuntime>(static serviceProvider => new AIChatRuntime(
            serviceProvider.GetRequiredService<SchemaChatOptions>(),
            serviceProvider.GetRequiredService<IChatClient>(),
            serviceProvider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance,
            serviceProvider.GetService<ILogger<AIChatRuntime>>() ?? NullLogger<AIChatRuntime>.Instance));

        return services.AddAppSchemaAssemblies(Assembly.GetExecutingAssembly());
    }
}
