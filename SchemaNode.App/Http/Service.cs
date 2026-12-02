using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Data;
using SchemaNode.Schema.Provider;
using SchemaNode.Utility;
using System.Reflection;

namespace SchemaNode.Http;

public static class Service
{
    /// <summary>
    /// Sets the api protocol
    /// </summary>
    public static IServiceCollection WithSchemaApiProtocol<T>(this IServiceCollection services) where T: class, ISchemaApiProtocol
    {
        services.AddTransient<ISchemaApiProtocol, T>();
        return services;
    }
    
    /// <summary>
    /// Enable schema apis
    /// </summary>
    /// <param name="app">The web application</param>
    /// <param name="prefix">the api prefix, default "schema"</param>
    /// <param name="suffix">the api suffix, like "action"</param>
    /// <param name="enableAppDataApi">Whether enable application data api for test</param>
    /// <param name="enableSchemaManage">Whether enable the embed schema management website</param>
    /// <param name="authorize">The authorization func</param>
    /// <param name="managePolicy">The authorization policy</param>
    /// <returns></returns>
    public static WebApplication UseSchemaApis(this WebApplication app, string prefix = "schema", string suffix = "", bool enableAppDataApi = false, bool enableSchemaManage = false,
        Func<HttpContext, Task<bool>>? authorize = null,
        string? managePolicy = null)
    {
        UrlPrefix = prefix;
        UrlSuffix = suffix;

        // may disable some apis in this assembly
        Assembly schemaAssembly = typeof(Service).Assembly;

        IServiceProviderIsService service = app.Services.GetRequiredService<IServiceProviderIsService>();
        bool hasSchemaStorage = service.IsService(typeof(IAppEntryStorageProvider));
        bool hasAppDataStorage = service.IsService(typeof(IAppDataProvider));

        ISchemaApiProtocol apiProtocol = app.Services.GetRequiredService<ISchemaApiProtocol>();

        // scan apis
        foreach ((SchemaApiType apiType, string url) in GetSchemaApis())
        {
            if (apiType.Api.Assembly == schemaAssembly)
            {
                // no storage no edit
                if (apiType.Api.FullName!.Contains("api.schema.edit", StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasSchemaStorage) continue;
                }
                else if (apiType.Api.FullName!.Contains("api.schema.application", StringComparison.OrdinalIgnoreCase))
                {
                    if (!hasAppDataStorage || !enableAppDataApi) continue;
                }
            }

            if (apiType.stream)
            {
                MethodInfo task = apiType.UseDefaultProtocol
                    ? typeof(Service).GetMethod(nameof(ProcessDefaultSchemaStreamApiAsync), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(apiType.Api, apiType.Request, apiType.Response)
                    : typeof(Service).GetMethod(nameof(ProcessSchemaStreamApiAsync), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(apiType.Api, apiType.Request, apiType.Response);
                app.MapPost(url, async (HttpContext ctx) =>
                {
                    Task res = (Task)task.Invoke(null, [ctx])!;
                    await res.ConfigureAwait(false);
                });
            }
            else
            {
                MethodInfo task = apiType.UseDefaultProtocol
                    ? typeof(Service).GetMethod(nameof(ProcessDefaultSchemaApiAsync), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(apiType.Api, apiType.Request, apiType.Response)
                    : typeof(Service).GetMethod(nameof(ProcessSchemaApiAsync), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(apiType.Api, apiType.Request, apiType.Response);
                app.MapPost(url, async (HttpContext ctx) =>
                {
                    Task<IResult> res = (Task<IResult>)task.Invoke(null, [ctx])!;
                    return await res.ConfigureAwait(false);
                });
            }
            Console.WriteLine($"<{apiType.Api.Name}> is now listening.");
        }

        // schema-node-man
        if (enableSchemaManage)
        {
            try
            {
                // schema manage web sites
                var manProvider =
                    new CachedZipFileProvider(typeof(SchemaApi<,>).Assembly, "SchemaNode.www.zip", "dist");

                var endpoint = app.MapGet("/schema-node-man", async context =>
                {
                    // authorization
                    if (authorize is not null)
                    {
                        var ok = await authorize(context).ConfigureAwait(false);
                        if (!ok)
                        {
                            context.Response.StatusCode = 403;
                            await context.Response.WriteAsync("Forbidden").ConfigureAwait(false);
                            return;
                        }
                    }

                    // add embedded meta
                    await using var stream = manProvider.GetFileInfo("index.html").CreateReadStream();
                    using var reader = new StreamReader(stream);
                    var html = await reader.ReadToEndAsync().ConfigureAwait(false);

                    // add <head> meta tag
                    html = html.Replace("</head>", string.Join("", [
                        "<meta name=\"schema-embedded\" content=\"true\">",
                        $"<meta name=\"schema-api-base-url\" content=\"/{prefix}\">",
                        $"</head>"
                    ]));

                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync(html).ConfigureAwait(false);
                });

                // add authorization policy
                if (!string.IsNullOrEmpty(managePolicy))
                    endpoint.RequireAuthorization(managePolicy);

                app.UseStaticFiles(new StaticFileOptions
                {
                    FileProvider = manProvider,
                    RequestPath = "/schema-node-man"
                });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Enable schema manager failed: {ex.Message}");
            }
        }

        return app;
    }

    static async Task<IResult> ProcessSchemaApiAsync<TApi, TRequest, TResponse>(HttpContext ctx)
        where TApi : SchemaApi<TRequest, TResponse>
        where TRequest : SchemaApiRequest
        where TResponse : SchemaApiResponse
    {
        var protocol = ctx.RequestServices.GetRequiredService<ISchemaApiProtocol>();
        return await protocol.ProcessAsync<TApi, TRequest, TResponse>(ctx).ConfigureAwait(false);
    }

    static async Task<IResult> ProcessDefaultSchemaApiAsync<TApi, TRequest, TResponse>(HttpContext ctx)
        where TApi : SchemaApi<TRequest, TResponse>
        where TRequest : SchemaApiRequest
        where TResponse : SchemaApiResponse
    {
        ISchemaApiProtocol protocol = new DefaultSchemaApiProtocol();
        return await protocol.ProcessAsync<TApi, TRequest, TResponse>(ctx).ConfigureAwait(false);
    }

    static async Task ProcessSchemaStreamApiAsync<TApi, TRequest, TResponse>(HttpContext ctx)
        where TApi : SchemaApi<TRequest, TResponse>
        where TRequest : SchemaApiRequest
        where TResponse : SchemaApiResponse
    {
        var protocol = ctx.RequestServices.GetRequiredService<ISchemaApiProtocol>();
        await protocol.ProcessStreamAsync<TApi, TRequest, TResponse>(ctx).ConfigureAwait(false);
    }

    static async Task ProcessDefaultSchemaStreamApiAsync<TApi, TRequest, TResponse>(HttpContext ctx)
        where TApi : SchemaApi<TRequest, TResponse>
        where TRequest : SchemaApiRequest
        where TResponse : SchemaApiResponse
    {
        ISchemaApiProtocol protocol = new DefaultSchemaApiProtocol();
        await protocol.ProcessStreamAsync<TApi, TRequest, TResponse>(ctx).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets all apis
    /// </summary>
    /// <returns></returns>
    internal static IEnumerable<(SchemaApiType, string url)> GetSchemaApis()
    {
        foreach (var api in ApiTypes)
        {
            yield return (api, GetRequestUrl(api.Request));
        }
    }

    /// <summary>
    /// Gets all enabled features
    /// </summary>
    public static string[]? GetEnableFeatures() => EnableFeatures.Count > 0 ? EnableFeatures.ToArray() : null;

    /// <summary>
    /// Enable feature
    /// </summary>
    public static void EnableFeature(string feature)
    {
        if (!string.IsNullOrWhiteSpace(feature) && !EnableFeatures.Contains(feature, StringComparer.OrdinalIgnoreCase))
            EnableFeatures.Add(feature.ToLowerInvariant());
    }

    static string GetRequestUrl(Type type)
    {
        string name = type.Name.EndsWith("request", StringComparison.OrdinalIgnoreCase)
            ? type.Name[..^"Request".Length]
            : type.Name;
        List<string> nameSegments = new();
        int nameSegmentStartIndex = 0;
        for (int i = 1; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]))
            {
                nameSegments.Add(name[nameSegmentStartIndex..i].ToLowerInvariant());
                nameSegmentStartIndex = i;
            }
        }
        // Add tail
        nameSegments.Add(name[nameSegmentStartIndex..].ToLowerInvariant());
        if (!nameSegments.Any())
            nameSegments.Add(name.ToLowerInvariant());
        return $"{(string.IsNullOrWhiteSpace(UrlPrefix) ? "" : $"{UrlPrefix}/")}{nameSegments.Aggregate(string.Empty, (segment0, segment) => !string.IsNullOrEmpty(segment0) ? $"{segment0}-{segment}" : segment)}{(string.IsNullOrWhiteSpace(UrlSuffix) ? "" : $".{UrlSuffix}")}";
    }

    /// <summary>
    /// Url prefix
    /// </summary>
    static string UrlPrefix { get; set; } = "";

    /// <summary>
    /// Url suffix
    /// </summary>
    static string UrlSuffix { get; set; } = "";

    internal static void AddApiType(Type type)
    {
        // Schema api
        Type apiBaseType = type.GetGenericBaseType(typeof(SchemaApi<,>))!;
        Type requestType = apiBaseType.GetGenericArguments()[0];
        Type responseType = apiBaseType.GetGenericArguments()[1];

        ApiTypes.Add(new SchemaApiType(type, requestType, responseType,
            type.GetCustomAttribute<NoProtocolAttribute>() != null,
            type.GetCustomAttribute<StreamAttribute>() != null));

        if (apiBaseType.GetCustomAttribute<FeatureAttribute>() is { } feature && !string.IsNullOrWhiteSpace(feature.Feature))
            EnableFeatures.Add(feature.Feature.ToLowerInvariant());
    }

    static readonly List<SchemaApiType> ApiTypes = new();
    static readonly List<string> EnableFeatures = new();
    internal record SchemaApiType(Type Api, Type Request, Type Response, bool UseDefaultProtocol, bool stream);
}
