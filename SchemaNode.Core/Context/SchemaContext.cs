using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SchemaNode.Enum;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Schema.Provider;
using SchemaNode.Utility;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;
using ArrayType = SchemaNode.Runtime.ArrayType;
using NamespaceType = SchemaNode.Runtime.NamespaceType;
using NodeType = SchemaNode.Runtime.NodeType;
using ValueType = SchemaNode.Runtime.ValueType;
// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable AccessToModifiedClosure
// ReSharper disable RedundantNameQualifier
// ReSharper disable VariableHidesOuterVariable

namespace SchemaNode.Context;

/// <summary>
/// The schema context
/// </summary>
public class SchemaContext(IServiceProvider services, ISchemaRuntime runtime): ISchemaContext, IDisposable
{
    #region Lock & Load

    const int LOCK_WAITING_DELAY = 5000;
    const string LOCK_AND_LOAD_KEY = "__LockAndLoad__";

    /// <summary>
    /// The load-lock identity of the current asynchronous flow. The identity is created only
    /// when the flow actually needs to load a schema, so flows sharing one context (full mode)
    /// do not serialize each other.
    /// </summary>
    private readonly AsyncLocal<Guid?> _loadLockFlow = new();

    private ConcurrentQueue<(Func<CancellationToken, Task> Task, CancellationToken Token)> _deferLoadTasks = [];

    #endregion

    #region Properties

    /// <summary>
    /// The services provider
    /// </summary>
    public IServiceProvider Services { get; } = services;
    
    /// <summary>
    /// The schema runtime
    /// </summary>
    public ISchemaRuntime Runtime { get; } = runtime;

    /// <summary>
    /// Works in system only mode
    /// </summary>
    internal bool SystemMode { get; set; }

    /// <summary>
    /// The context works in full mode, all relations will be applied to data node
    /// </summary>
    public bool FullMode { get; set; }

    /// <summary>
    /// The locale settings
    /// </summary>
    public string? Locale { get; set; }

    /// <summary>
    /// Gets the logger
    /// </summary>
    ILogger Logger => _loggerThunk.Value;
    readonly Lazy<ILogger> _loggerThunk = new(services.GetRequiredService<ILogger<SchemaContext>>);

    /// <summary>
    /// The context item
    /// </summary>
    readonly ConcurrentDictionary<Type, object> _contextItems = [];
    
    /// <summary>
    /// The system access
    /// </summary>
    public SystemAccess System => Services.GetRequiredService<SystemAccess>();
    
    #endregion
    
    #region Service Resolution

    /// <summary>
    /// Gets the required service
    /// </summary>
    public T GetRequiredService<T>() where T: notnull => Services.GetRequiredService<T>();
    
    /// <summary>
    /// Gets the required service
    /// </summary>
    public object GetRequiredService(Type serviceType) => Services.GetRequiredService(serviceType);
    
    /// <summary>
    /// Gets the service
    /// </summary>
    public T? GetService<T>() where T: notnull => Services.GetService<T>();
    
    /// <summary>
    /// Gets the service
    /// </summary>
    public object? GetService(Type serviceType) => Services.GetService(serviceType);
    
    /// <summary>
    /// Gets the services
    /// </summary>
    public IEnumerable<T> GetServices<T>() where T: notnull => Services.GetServices<T>();
    
    /// <summary>
    /// Gets the services
    /// </summary>
    public IEnumerable<object?> GetServices(Type serviceType) => Services.GetServices(serviceType);

    #endregion

    #region Log

    /// <summary>
    /// Log debug message
    /// </summary>
    public void LogDebug(string message, params object?[] args) => Logger.LogDebug(message, args);
    
    /// <summary>
    /// Log information message
    /// </summary>
    public void LogInformation(string message, params object?[] args) => Logger.LogInformation(message, args);
    
    /// <summary>
    /// Log warning message
    /// </summary>
    public void LogWarning(string message, params object?[] args) => Logger.LogWarning(message, args);
    
    /// <summary>
    /// Log error message
    /// </summary>
    public void LogError(Exception ex, string message, params object?[] args) => Logger.LogError(ex, message, args);

    /// <summary>
    /// Log error message
    /// </summary>
    public void LogError(string message, params object?[] args) => Logger.LogError(message, args);
    
    #endregion
    
    #region Methods

    public void DeferLoadTask(Func<CancellationToken, Task> task, CancellationToken token = default)
    {
        if (task == null) return;
        _deferLoadTasks.Enqueue((task, token));
    }

    private async Task ProcessDeferLoadTasksAsync()
    {
        while (_deferLoadTasks.TryDequeue(out var item))
        {
            try
            {
                await item.Task(item.Token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                LogError(e, "Deferred load task failed");
            }
        }
    }

    /// <summary>
    /// Gets the schema node type by name
    /// </summary>
    public async Task<NodeType?> GetNodeTypeAsync(string fullName, IReadOnlyList<GenericParameter>? generics = null, IReadOnlyList<NodeType>? genericParams = null, bool reload = false, CancellationToken token = default)
    {
        fullName = fullName.ToLower();

        // generic type for simple
        if (generics?.FindIndex(g => g.Name.Equals(fullName, StringComparison.OrdinalIgnoreCase)) is {} gIdx and >= 0)
            return genericParams?.ElementAtOrDefault(gIdx) ?? new GenericType { Name = generics[gIdx].Name };

        // registered type
        SchemaRuntime schemaRuntime = Runtime as SchemaRuntime ?? throw new InvalidOperationException();
        SpanReader spans = fullName;

        // try use existed node type directly, reload means only need load it when it existed
        NodeType? node = await LoadNodeTypeAsync(schemaRuntime.RootNamespace, spans).ConfigureAwait(false);
        while (node != null && spans.NextNamespace())
            node = await LoadNodeTypeAsync(node, spans).ConfigureAwait(false);
        return node;

        async Task<NodeType?> LoadNodeTypeAsync(NodeType node, SpanReader spans)
        {
            ReadOnlySpan<char> next = spans.Current;
            string nextVal = next.IsEmpty ? "" : next.ToString();

            NamespaceType? parent = node as NamespaceType;
            NodeType? result = node;
            if (!next.IsEmpty)
            {
                // Generic Types
                if (next.StartsWith('<'))
                {
                    if (!spans.IsEnd || !next.EndsWith('>'))
                    {
                        LogError("Invalid generic type format for {schemaName}", fullName);
                        return null;
                    }
                    string key = next.Contains(' ') ? next.ToString().Where(c => !char.IsWhiteSpace(c)).ToArray().AsSpan().ToString() : next.ToString();

                    // Check cache, allow duplicate if next contains different spaces (e.g. List<T> vs List< T >), keep it simple
                    if (node.GetGenericType(key) is { } genType && genType.Loaded) return genType;

                    List<NodeType> genParams = [];
                    SpanReader genericReader = next[1..^1];

                    // Convert <T1, T2> to [T1, T2]
                    bool isTemplate = false;
                    while(genericReader.NextGenericParam())
                    {
                        string genericParam = genericReader.Current.ToString();
                        if (string.IsNullOrWhiteSpace(genericParam)) return null;
                        if (generics is { Count: > 0 })
                        {
                            int index = generics.FindIndex(g => genericParam.Equals(g.Name, StringComparison.OrdinalIgnoreCase));
                            if (index >= 0)
                            {
                                if (genericParams != null && index < genericParams.Count)
                                {
                                    genParams.Add(genericParams[index]);
                                    continue;
                                }
                                isTemplate = true;
                            }
                        }
                        
                        NodeType? type = await GetNodeTypeAsync(genericParam, generics, genericParams, token: token).ConfigureAwait(false);
                        if (type == null) return null;
                        genParams.Add(type);
                    }
                    // template means the generic type is not fully specified, just return the template node type
                    if (isTemplate) return node;

                    if (node.Generics == null || node.Generics.Count != genParams.Count)
                    {
                        LogError("Generic type count mismatch for {schemaName}, expected {expected} but got {actual}", fullName, node.Generics?.Count ?? 0, genParams.Count);
                        return null;
                    }
                    key = $"<{string.Join(",", genParams.Select(g => g.Name))}>";
                    fullName = $"{node.Name}{key}";

                    // Check if the generic type is already loaded
                    genType = node.GetGenericType(key);
                    Guid genFlowId = _loadLockFlow.Value ??= Guid.NewGuid();
                    bool acquired = schemaRuntime.LockLoading.TryGetValue(LOCK_AND_LOAD_KEY, out Guid genOwner) && genOwner == genFlowId;
                    if (genType != null && (genType.Loaded || acquired))
                        return genType;

                    // lock and load
                    bool genAcquiredHere = false;
                    if (!acquired)
                    {
                        if (!schemaRuntime.LockLoading.TryAdd(LOCK_AND_LOAD_KEY, genFlowId))
                        {
                            while (!acquired)
                            {
                                genType ??= node.GetGenericType(key);
                                if (genType != null && genType.Loaded)
                                    return genType;
                                if (schemaRuntime.LockLoading.TryAdd(LOCK_AND_LOAD_KEY, genFlowId))
                                {
                                    acquired = true;
                                    genAcquiredHere = true;
                                    break;
                                }
                                await Task.Delay(10, token).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            acquired = true;
                            genAcquiredHere = true;
                        }
                    }

                    try
                    {
                        // Create generic type
                        genType = ActivatorUtilities.CreateInstance(Services, node.GetType()) as NodeType;
                        if (genType == null)
                        {
                            LogError("Generic type {schemaName} load failed", fullName);
                            return null;
                        }

                        node.SetGenericType(key, genType);
                        await genType.LoadTypeAsync(this, node.GetNodeSchema(schemaRuntime)!, genParams.ToArray(), token).ConfigureAwait(false);
                        return genType;
                    }
                    catch (Exception e)
                    {
                        LogError(e, "Generic type {schemaName} load failed", fullName);
                        throw;
                    }
                    finally
                    {
                        if (genAcquiredHere)
                        {
                            await ProcessDeferLoadTasksAsync().ConfigureAwait(false);
                            if (schemaRuntime.LockLoading.TryGetValue(LOCK_AND_LOAD_KEY, out Guid current) && current == genFlowId)
                                schemaRuntime.LockLoading.TryRemove(LOCK_AND_LOAD_KEY, out _);
                        }
                    }
                }

                // Get loaded node type
                result = parent?.GetNodeType(nextVal);
            }
            // reload means don't load it if not existed
            if (result == null && reload || result?.Loaded == true && !(spans.IsEnd && reload))
                return result;

            string schemaName = parent != result ? $"{parent?.Name}.{nextVal}".Trim('.') : nextVal;

            // If in loading state, return the loading task to avoid deadlock
            Guid flowId = _loadLockFlow.Value ??= Guid.NewGuid();
            bool acquire = schemaRuntime.LockLoading.TryGetValue(LOCK_AND_LOAD_KEY, out Guid owner) && owner == flowId;
            if (result != null && acquire) return result;

            // lock and load
            bool acquiredHere = false;
            if (!acquire)
            {
                if (!schemaRuntime.LockLoading.TryAdd(LOCK_AND_LOAD_KEY, flowId))
                {
                    while (true)
                    {
                        result ??= parent?.GetNodeType(nextVal);
                        if (result != null && result.Loaded)
                            return result;
                        if (schemaRuntime.LockLoading.TryAdd(LOCK_AND_LOAD_KEY, flowId))
                        {
                            acquire = true;
                            acquiredHere = true;
                            break;
                        }
                        await Task.Delay(10, token).ConfigureAwait(false);
                    }
                }
                else
                {
                    acquire = true;
                    acquiredHere = true;
                }
            }

            try
            {
                // loading
                NodeSchema? schema = await LoadNodeSchemaAsync(parent != result ? parent : null, nextVal, token).ConfigureAwait(false);
                if (schema == null) return null;

                // node type
                Type nodeType = schemaRuntime.GetNodeType(schema.Kind) ?? typeof(NodeType);
                result ??= ActivatorUtilities.CreateInstance(Services, nodeType) as NodeType;
                if (result == null)
                {
                    LogError("[Runtime]Schema Type {schemaName} load failed", schema.FullName);
                    return null;
                }

                // cache by segment name (next), because result.Name is empty until LoadTypeAsync sets Schema
                NodeSchema[]? schemas = schema.Schemas;
                schema.Schemas = null;
                if (parent != result)
                {
                    parent?.SaveNodeSchema(schema);
                    parent?.SaveNodeType(nextVal, result);
                }

                // Load the schema
                LogDebug("[Runtime]Schema Type {schemaName} loading", schema.FullName);
                await result.LoadTypeAsync(this, schema, token: token).ConfigureAwait(false);

                // Save sub-namespaces for the namespace
                if (result is NamespaceType ns && schemas is { Length: > 0 })
                    foreach (NodeSchema s in schemas)
                        ns.SaveNodeSchema(s);

                // Generic Types Reloading
                foreach (NodeType g in result.GetGenericTypes())
                    await g.LoadTypeAsync(this, schema.Clone(schemaRuntime), g.GenericParams!.ToArray(), token).ConfigureAwait(false);

                LogDebug("[Runtime]Schema Type {schemaName} working", schema.FullName);
                return result;
            }
            catch (Exception e)
            {
                LogError(e, "[Runtime]Schema Type {schemaName} load failed", schemaName);
                throw;
            }
            finally
            {
                // simple lock to avoid conflict access
                if (acquiredHere)
                {
                    await ProcessDeferLoadTasksAsync().ConfigureAwait(false);
                    if (schemaRuntime.LockLoading.TryGetValue(LOCK_AND_LOAD_KEY, out Guid current) && current == flowId)
                        schemaRuntime.LockLoading.TryRemove(LOCK_AND_LOAD_KEY, out _);
                }
            }
        }
        
        async Task<NodeSchema?> LoadNodeSchemaAsync(NamespaceType? @namespace, string name, CancellationToken token = default)
        {
            // get loaded schema from namespace if not in reload mode
            NodeSchema? schema = reload ? null : @namespace?.GetNodeSchema(name);
            if (schema != null && schema.Kind != NODE_KIND_NAMESPACE) return schema;
            
            // system schema
            string schemaName = $"{@namespace?.Name}.{name}".Trim('.');
            schema = SetSchemaState(schemaRuntime.GetSystemSchema(schemaName), SchemaLoadState.System);
            if (SystemMode) return schema;

            // 3rd schema provider
            foreach (INodeSchemaProvider provider in GetServices<INodeSchemaProvider>())
            {
                try
                {
                    using CancellationTokenSource cts = new(LOCK_WAITING_DELAY);
                    using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, token);
                    NodeSchema[] loadSchemas = await provider.GetSchemaAsync([schemaName], linkedCts.Token).ConfigureAwait(false);
                    if (loadSchemas.Length == 0) continue;
                    NodeSchema loadSchema = SetSchemaState(loadSchemas[0], SchemaLoadState.Service, provider)!;

                    // check && combine
                    if (schema == null)
                    {
                        schema = loadSchema;
                        continue;
                    }
                    schema.LoadState |= loadSchema.LoadState;
                    schema.Provider ??= loadSchema.Provider;
                    
                    // CombineProperties extensions
                    schema.CombineProperties(loadSchema, schemaRuntime, schemaRuntime.GetSchemaKindByNodeKind(schema.Kind));

                    if (!loadSchema.Kind.Equals(NODE_KIND_NAMESPACE, StringComparison.OrdinalIgnoreCase) ||
                        loadSchema.Schemas == null || loadSchema.Schemas.Length == 0) continue;
                    
                    if (schema.Schemas == null || schema.Schemas.Length == 0)
                    {
                        schema.Schemas = loadSchema.Schemas;
                        continue;
                    }
                    
                    // combine namespaces
                    List<NodeSchema>? otherSchemas = null;
                    foreach (NodeSchema otherSchema in loadSchema.Schemas)
                    {
                        int index = Array.FindIndex(schema.Schemas, s => s.Name.Equals(otherSchema.Name, StringComparison.OrdinalIgnoreCase));
                        if (index >= 0)
                        {
                            if (schema.Schemas[index].Kind.Equals(otherSchema.Kind, StringComparison.OrdinalIgnoreCase))
                                schema.Schemas[index].CombineProperties(otherSchema, schemaRuntime, schemaRuntime.GetSchemaKindByNodeKind(otherSchema.Kind));
                        }
                        else
                        {
                            otherSchemas ??= [];
                            otherSchemas.Add(otherSchema);
                        }
                    }
                    if (otherSchemas != null)
                        schema.Schemas = schema.Schemas.Concat(otherSchemas).ToArray();
                }
                catch(Exception e)
                {
                    LogError(e, $"Failed to load schema '{schemaName}' from schema provider '{provider.GetType().FullName}'.");
                }
            }
            return schema;
        }

        NodeSchema? SetSchemaState(NodeSchema? schema, SchemaLoadState loadState, INodeSchemaProvider? provider = null)
        {
            schema?.Provider = provider?.GetType();
            schema?.LoadState = loadState;
            if (schema?.Kind != NODE_KIND_NAMESPACE || schema.Schemas == null || schema.Schemas.Length == 0) return schema;
            foreach (NodeSchema s in schema.Schemas)
                SetSchemaState(s, loadState, provider);
            return schema;
        }
    }

    /// <summary>
    /// Gets the schema node of specific type
    /// </summary>
    public async Task<T?> GetNodeTypeAsync<T>(string schemaName, IReadOnlyList<GenericParameter>? generics = null, IReadOnlyList<NodeType>? genericParams = null, bool reload = false, CancellationToken token = default) where T : class
        => await GetNodeTypeAsync(schemaName, generics, genericParams, reload, token).ConfigureAwait(false) as T;
    
    /// <summary>
    /// Gets the value type's array type
    /// </summary>
    /// <param name="elementType"></param>
    /// <returns></returns>
    public async Task<ArrayType?> GetArrayNodeTypeAsync(IValueTypeAccess elementType, CancellationToken token = default)
        => elementType as ArrayType ?? ((elementType as ValueType)?.ArrayType ?? await GetNodeTypeAsync<ArrayType>((Runtime as SchemaRuntime)!.GetSystemArraySchema(elementType.Name)!, token: token).ConfigureAwait(false));
    
    /// <summary>
    /// Gets the schema node from value
    /// </summary>
    public async Task<IValueAccess?> GetSchemaNodeAsync(object? value, IValueTypeAccess? expectedType = null, bool onlyValid = false, CancellationToken token = default)
    {
        if (value == null) return expectedType?.Create(this, (object?)null);

        if (expectedType == null)
        {
            switch (value)
            {
                case JsonValue jsonValue:
                {
                    var (_, t) = jsonValue.ParseValueAndType();
                    string? schemaType = t?.GetSchemaType();
                    expectedType = !string.IsNullOrEmpty(schemaType) ? await GetNodeTypeAsync<ValueType>(schemaType, token: token).ConfigureAwait(false) : null;
                    break;
                }
                case JsonNode:
                case JsonElement:
                    break; // can't handle it without expected type
                default:
                {
                    ConcurrentDictionary<Type, IValueTypeAccess> cacheItem = GetSchemeCacheItem().TypeCache;
                    Type valueType = value.GetType();
                    if (cacheItem.TryGetValue(valueType, out IValueTypeAccess? cached))
                    {
                        expectedType = cached;
                    }
                    else
                    {
                        string? name = (Runtime as SchemaRuntime)!.GetTypeSchema(valueType);
                        if (!string.IsNullOrWhiteSpace(name))
                            expectedType = await GetNodeTypeAsync<ValueType>(name, token: token).ConfigureAwait(false);
                        expectedType ??= new GenericType();
                        cacheItem[valueType] = expectedType;
                    }
                    break;
                }
            }
        }

        if (expectedType != null && expectedType is not GenericType)
        {
            try
            {
                if (!onlyValid) return expectedType.Create(this, value);
                var node = await expectedType.ValidateValueAsync(this, value, token).ConfigureAwait(false);
                return node?.IsValid == true ? node : null;
            }
            catch (Exception e)
            {
                LogError(e, "Failed to convert value to expected type {expectedType}", expectedType.Name);
                return null;
            }
        }
        return null;
    }

    /// <summary>
    /// Gets the property type by property name and schema kinds
    /// </summary>
    public Task<Runtime.PropertyType?> GetPropertyType(string property, params string?[] kinds)
        => GetPropertyType(property, default(CancellationToken), kinds);

    /// <summary>
    /// Gets the property type by property name and schema kinds
    /// </summary>
    public async Task<Runtime.PropertyType?> GetPropertyType(string property, CancellationToken token, params string?[] kinds)
    {
        if (string.IsNullOrWhiteSpace(property)) return null;
        // for compatibility, if property contains dot, try to get the property type directly
        if (property.Contains('.'))
        {
            var ptype = await GetNodeTypeAsync<Runtime.PropertyType>(property, token: token).ConfigureAwait(false);
            if (ptype != null) return ptype;
        }
        foreach (var kind in kinds)
        {
            if (string.IsNullOrWhiteSpace(kind)) continue;
            foreach (var propType in Runtime.GetSchemaKindPropertyTypes(kind))
            {
                if (propType.GetSchemaType() is not { } schemaType || string.IsNullOrWhiteSpace(schemaType)) continue;

                string name = propType.GetPropertyName();
                if (property.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return await GetNodeTypeAsync<Runtime.PropertyType>(schemaType, token: token).ConfigureAwait(false);
            }
        }
        return null;
    }

    #endregion

    #region Context Items

    /// <summary>
    /// Sets the context item
    /// </summary>
    public void SetContextItem(Type type, object? value)
    {
        if (_contextItems.ContainsKey(type))
        {
            if (_contextItems[type] == value) return;
            if (_contextItems.TryRemove(type, out object? org) && org != value)
                (org as IDisposable)?.Dispose();
        }
        if(value != null)
            _contextItems[type] = value;
    }

    /// <summary>
    /// Sets the context item
    /// </summary>
    public void SetContextItem<T>(T? value) where T : class => SetContextItem(typeof(T), value);

    /// <summary>
    /// Gets context item result, try to get from context item provider if not exist in context items
    /// </summary>
    object? GetContextItemResult(Type type, bool asDataNode = false)
    {
        if (_contextItems.TryGetValue(type, out object? result)) return result;
        
        // try with context item provider
        (string SchemaType, Type ProviderType, Type ItemType)? info = GetRequiredService<SchemaContextItemProvider>().GetProviderType(type);
        if (info == null) return null;
        return GetService(info.Value.ProviderType) is ISchemaContextItemProvider { HasItem: true } provider && provider.TryGetItem(out object? item)
            ? asDataNode ? CreateContextItemNode(info.Value.SchemaType, item) : item
            : null;
    }

    /// <summary>
    /// Synchronously resolves a context item's value type and creates the data node on the
    /// <b>calling</b> thread, but runs the type load itself on a thread-pool thread. Callers are
    /// synchronous paths (scope evaluation, expression access) that may execute on a UI thread:
    /// a blocked UI thread would deadlock the load chain's continuations, which are posted back
    /// to that same synchronization context.
    /// </summary>
    private IValueAccess? CreateContextItemNode(string schemaType, object? item)
        => Task.Run(() => GetNodeTypeAsync<ValueType>(schemaType)).ConfigureAwait(false).GetAwaiter().GetResult()?.Create(this, item);
    
    /// <summary>
    /// Gets the context item with the given type
    /// </summary>
    public T? GetContextItem<T>() where T : class
    {
        object? result = GetContextItemResult(typeof(T));
        return result as T ?? default(T?);
    }
    
    /// <summary>
    /// Gets the context item as data node
    /// </summary>
    public IValueAccess? GetContextItem(Type type) => GetContextItemResult(type, true) as IValueAccess;

    /// <summary>
    /// Gets the context item
    /// </summary>
    internal IValueAccess? GetContextItem(string contextItem)
    {
        if (string.IsNullOrWhiteSpace(contextItem)) return null;
        string[] split = contextItem.Split('.', 2);
        if (split.Length == 0) return null;
        (string SchemaType, Type ProviderType, Type ItemType)? info = GetRequiredService<SchemaContextItemProvider>().GetProviderType(split[0]);
        if (info == null) return null;
        var result = GetService(info.Value.ProviderType) is ISchemaContextItemProvider { HasItem: true } provider && provider.TryGetItem(out object? item)
            ? CreateContextItemNode(info.Value.SchemaType, item)
            : null;
        return result != null && split.Length > 1 ? result.GetAccessValue(split[1]) : result;
    }
    
    /// <summary>
    /// Copys the schema context item from source to target
    /// </summary>
    public void CopySchemaContextItem(SchemaContext source)
    {
        // save direct context items
        foreach (var pair in source._contextItems)
            SetContextItem(pair.Key, pair.Value);
        
        // save context items for providers
        foreach ((string SchemaType, Type ProviderType, Type ItemType) info in GetRequiredService<SchemaContextItemProvider>().GetProviderTypes)
        {
            if (source.GetService(info.ProviderType) is ISchemaContextItemProvider { HasItem: true } provider && provider.TryGetItem(out object? item))
            {
                if (item != null)
                    (GetService(info.ProviderType) as ISchemaContextItemProvider)?.TrySetItem(item);
            }
        }
    }

    /// <summary>
    /// Gets or creates the context item
    /// </summary>
    public T GetOrAddContextItem<T>(Func<T> factory) where T : class => (T)_contextItems.GetOrAdd(typeof(T), _ => factory());

    /// <summary>
    /// Gets or creates the context item
    /// </summary>
    public T GetOrAddContextItem<T>() where T : class, new() => (T)_contextItems.GetOrAdd(typeof(T), _ => new T());

    #endregion

    #region Implementation of IDisposable


    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        foreach (KeyValuePair<Type, object> item in _contextItems)
            (item.Value as IDisposable)?.Dispose();

        if (_loadLockFlow.Value is { } flowId && Runtime is SchemaRuntime runtime &&
            runtime.LockLoading.TryGetValue(LOCK_AND_LOAD_KEY, out Guid owner) && owner == flowId)
        {
            runtime.LockLoading.TryRemove(LOCK_AND_LOAD_KEY, out _);
        }
    }

    #endregion

    #region Scheme Cache Item

    SchemeCacheItem GetSchemeCacheItem() => GetOrAddContextItem(() => new SchemeCacheItem(new ConcurrentDictionary<Type, IValueTypeAccess>()));
    record SchemeCacheItem(ConcurrentDictionary<Type, IValueTypeAccess> TypeCache);

    #endregion
}

/// <summary>
/// The system node type access
/// </summary>
public class SystemAccess
{
    /// <summary>
    /// The system namespace self
    /// </summary>
    public Runtime.NamespaceType Self { get; internal set; } = null!;
    
    /// <summary>
    /// THe bool type
    /// </summary>
    public Runtime.BoolType Bool { get; internal set; } = null!;

    /// <summary>
    /// The string type
    /// </summary>
    public Runtime.StringType String { get; internal set; } = null!;

    /// <summary>
    /// The decimal type
    /// </summary>
    public Runtime.DecimalType Decimal { get; internal set; } = null!;

    /// <summary>
    /// The int type
    /// </summary>
    public Runtime.IntType Int { get; internal set; } = null!;

    /// <summary>
    /// The date type
    /// </summary>
    public Runtime.DateType Date { get; internal set; } = null!;

    /// <summary>
    /// The context type
    /// </summary>
    public Runtime.StructType Context { get; internal set; } = null!;

    /// <summary>
    /// The object type
    /// </summary>
    public Runtime.ObjectType Object { get; internal set; } = null!;

    /// <summary>
    /// The locale string type
    /// </summary>
    public Runtime.StructType LocaleString { get; internal set; } = null!;
}