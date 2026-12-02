using System.Collections.Concurrent;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Schema;
using SchemaNode.Enum;
using SchemaNode.Property.Function;
using SchemaNode.Property.Core;
using SchemaNode.Struct;
using SchemaNode.Utility;
using static SchemaNode.Utility.Constant;
using SchemaNode.Runtime.Interface;
using SchemaNode.Node;

namespace SchemaNode.Runtime;

/// <summary>
/// The in-memory schema representation
/// </summary>
public class NodeType: INodeReferences, IDisposable, IErrorProvider, IPropertyProvider
{
    #region Fields
    
    // generic
    private ConcurrentDictionary<string, NodeType>? _genericMap;
    private ConcurrentDictionary<string, NodeType>.AlternateLookup<ReadOnlySpan<char>>? _genericMapLookup;

    // properties
    private IProperty[]? _props;
    private NodeType[]? _refTypes;

    // used by
    private ConcurrentDictionary<NodeType, bool>? _usedBy;
    private ConcurrentDictionary<Type, ConcurrentDictionary<object, bool>>? _usedByOther;

    #endregion

    #region Properties
    
    public ISchemaRuntime? Runtime { get; private set; }
    
    /// <summary>
    /// The parent
    /// </summary>
    public NamespaceType? Namespace { get; private set; }

    /// <summary>
    /// The node schema
    /// </summary>
    protected NodeSchema? Schema { get; private set; }

    /// <summary>
    /// For quick use
    /// </summary>
    internal NodeSchema? SchemaRef => Schema;

    /// <summary>
    /// The namespace
    /// </summary>
    public string Name => Schema != null 
        ? GenericParams is { Count: > 0 }
            ? $"{Schema.FullName}<{string.Join(",", GenericParams.Select(g => g.Name))}>" 
            : Schema.FullName 
        : string.Empty;

    /// <summary>
    /// The name without template arguments
    /// </summary>
    public string BaseName => Schema?.FullName ?? string.Empty;

    /// <summary>
    /// The node schema type
    /// </summary>
    public string Kind => Schema?.Kind ?? SCHEMA_KIND_NODE;

    /// <summary>
    /// The schema kind
    /// </summary>
    public string SchemaKind => (Runtime as SchemaRuntime)?.GetSchemaKindByNodeKind(Kind) ?? Kind;

    /// <summary>
    /// The schema node error code
    /// </summary>
    public string? Error { get; set; }
    
    /// <summary>
    /// The scheme provider used to load the node
    /// </summary>
    public Type? Provider => Schema?.Provider;
    
    /// <summary>
    /// The type is loaded
    /// </summary>
    public bool Loaded { get; internal set; }

    /// <summary>
    /// The load state
    /// </summary>
    public SchemaLoadState LoadState => Schema?.LoadState ?? SchemaLoadState.Service;

    /// <summary>
    /// Whether the node is used
    /// </summary>
    public virtual bool IsUsed => _usedBy is { IsEmpty: false } || _usedByOther is { IsEmpty: false } && _usedByOther.Any(k => !k.Value.IsEmpty);

    #endregion
    
    #region Generic
    
    /// <summary>
    /// The generics
    /// </summary>
    public IReadOnlyList<GenericParameter>? Generics { get; private set; }

    /// <summary>
    /// The generic parameters
    /// </summary>
    public IReadOnlyList<NodeType>? GenericParams { get; private set; }
    
    /// <summary>
    /// The node type is generic template
    /// </summary>
    public bool IsGeneric => GenericParams is not { Count: > 0 } && Generics is { Count: > 0 };

    #endregion
    
    #region Abstract

    /// <summary>
    /// Load the schema data
    /// </summary>
    public virtual Task LoadAsync(SchemaContext context, CancellationToken token = default) => Task.CompletedTask;

    /// <summary>
    /// Unload the type
    /// </summary>
    public virtual void Unload() { }

    /// <summary>
    /// Gets the csharp type
    /// </summary>
    public virtual Type? GetCsharpType(bool nullable = false) => Schema?.Type;
    
    #endregion
    
    #region Methods

    /// <summary>
    /// Load the type with the schema, including properties, constraints and ref types
    /// </summary>
    internal virtual async Task LoadTypeAsync(SchemaContext context, NodeSchema schema, IReadOnlyList<NodeType>? genericParams = null, CancellationToken token = default)
    {
        // load basic info
        Namespace = !string.IsNullOrWhiteSpace(schema.Namespace) ? await context.GetNodeTypeAsync<NamespaceType>(schema.Namespace, token: token).ConfigureAwait(false) : null;
        Schema = schema;
        GenericParams = genericParams is { Count: > 0 } ? genericParams : null;

        string name = Name.ToLower();
        Runtime = context.Runtime;
        SchemaRuntime runtime = (Runtime as SchemaRuntime)!;

        // reset
        UnloadType();
        Error = null;
        
        // load properties
        List<IProperty> props = schema.GetProperties(context.Runtime.GetSchemaKindPropertyTypes(SCHEMA_KIND_NODE)).ToList();
        int max = props.Count;
        for(int i = 0; i < max; i++)
        {
            if (props[i].GetValue<PropertyOwner>(true) is not { } s || s.AttachKind is not { } attachKind) continue;
            if (schema.Kind.Equals(attachKind, StringComparison.OrdinalIgnoreCase) || 
                $"{SCHEMA_KIND_NODE}.{schema.Kind}".Equals(attachKind, StringComparison.OrdinalIgnoreCase) ||
                attachKind.StartsWith($"{SCHEMA_KIND_NODE}.{schema.Kind}."))
            {
                props.AddRange(s.GetProperties(runtime!.GetSchemaKindPropertyTypes(runtime!.GetSchemaKindByNodeKind(schema.Kind))));
            }
        }

        _props = props.Count > 0 ? props.ToArray() : null;
        Generics = GetProperty<Generics>()?.Value;

        await LoadAsync(context, token).ConfigureAwait(false);
        Loaded = true;

        context.DeferLoadTask(async deferToken =>
        {
            (_refTypes, string? error) = await schema.LoadPropertiesAsync(context, props, this as ValueType, deferToken).ConfigureAwait(false);
            Error ??= error;

            // Loading schema properties after loading, to avoid cycle ref
            _refTypes = GenericParams == null ? _refTypes : null;

            // Register UsedBy
            foreach (NodeType referenceType in GenericParams ?? GetReferenceTypes())
            {
                if (referenceType is not GenericType)
                    referenceType.AddUsedBy(this);
            }

            // notify reload
            NotifyReload([]);
        }, token);
    }

    private void UnloadType()
    {
        if (GenericParams != null)
            foreach (NodeType node in GenericParams)
                node.RemoveUsedBy(this);
        else
            foreach (NodeType node in GetReferenceTypes())
                node.RemoveUsedBy(this);
        Unload();
    }

    /// <summary>
    /// Add more properties for type
    /// </summary>
    protected void AddProperties(IEnumerable<IProperty> properties)
    {
        if (properties is null) return;
        _props ??= [];
        _props = _props.Concat(properties).ToArray();
    }

    /// <summary>
    /// Gets the property with given type
    /// </summary>
    public virtual T? GetProperty<T>() where T : class, IProperty => _props?.OfType<T>().FirstOrDefault();

    /// <summary>
    /// Gets the constraints
    /// </summary>
    public virtual IEnumerable<T> GetProperties<T>() where T : IProperty => _props?.OfType<T>() ?? [];
    
    /// <summary>
    /// Gets the generic map
    /// </summary>
    internal NodeType? GetGenericType(ReadOnlySpan<char> name)
    {
        if (_genericMap == null) return null;
        _genericMapLookup ??= _genericMap.GetAlternateLookup<ReadOnlySpan<char>>();
        return _genericMapLookup.Value.TryGetValue(name, out NodeType? node) ? node : null;
    }

    /// <summary>
    /// Sets the generic map
    /// </summary>
    internal void SetGenericType(ReadOnlySpan<char> name, NodeType node)
    {
        _genericMap ??= [];
        _genericMap[name.ToString()] = node;
    }
    
    /// <summary>
    /// Gets all generated generic types
    /// </summary>
    /// <returns></returns>
    internal IEnumerable<NodeType> GetGenericTypes()
    {
        if (_genericMap == null) yield break;
        foreach (NodeType g in _genericMap.Values)
            yield return g;
    }
    
    /// <summary>
    /// Gets the node schema
    /// </summary>
    public NodeSchema? GetNodeSchema(ISchemaRuntime? runtime = null) => Schema?.Clone(runtime);

    #endregion

    #region UsedBy
    
    /// <summary>
    /// Used by unknown objects
    /// </summary>
    public virtual void AddUsedBy<T>(T usedBy)
    {
        if ((LoadState & SchemaLoadState.System) == SchemaLoadState.System) return;
        
        // track the used by for schema types, which is important for schema update and refactor
        if (usedBy is NodeType any)
        {
            _usedBy ??= new ConcurrentDictionary<NodeType, bool>();
            _usedBy.TryAdd(any, true);
            return;
        }
        
        // system types are not tracked

        _usedByOther ??= new ConcurrentDictionary<Type, ConcurrentDictionary<object, bool>>();
        _usedByOther.GetOrAdd(typeof(T), _ => new ConcurrentDictionary<object, bool>()).TryAdd(usedBy!, true);
    }

    /// <summary>
    /// Remove a ref from another node
    /// </summary>
    public virtual void RemoveUsedBy<T>(T usedBy)
    {
        if (usedBy is NodeType any)
        {
            _usedBy?.TryRemove(any, out _);
            return;
        }
        
        if (_usedByOther != null && _usedByOther.TryGetValue(typeof(T), out ConcurrentDictionary<object, bool>? dict))
            dict.TryRemove(usedBy!, out _);
    }

    /// <summary>
    /// Gets the nodes that reference this node, only return node types, other types are not tracked and will not be returned
    /// </summary>
    public IEnumerable<NodeType> GetUsedBy() => _usedBy?.Keys ?? [];

    /// <summary>
    /// Gets the other types that reference this node
    /// </summary>
    public IEnumerable<T> GetUsedBy<T>() => typeof(T) == typeof(NodeType)
        ? (_usedBy?.Keys.OfType<T>() ?? [])
        : _usedByOther?.TryGetValue(typeof(T), out ConcurrentDictionary<object, bool>? dict) == true
            ? dict.Keys.OfType<T>()
            : [];

    // @TODO: need full mechanism
    public void NotifyReload(NodeType[] others)
    {
        if (others.Any(o => o == this)) return;
        others = others.Append(this).ToArray();
        if (_usedBy != null)
        {
            foreach(var handler in _usedBy.Keys.OfType<INodeTypeReLoadHandler>())
            {
                try
                {
                    handler.OnNodeTypeLoaded(others);
                }
                catch
                {
                    // path
                }
            }
        }

        if (_usedByOther is null) return;
        foreach(var dict in _usedByOther.Values)
        {
            foreach(var handler in dict.Keys.OfType<INodeTypeReLoadHandler>())
            {
                try
                {
                    handler.OnNodeTypeLoaded(others);
                }
                catch
                {
                    // pass
                }
            }
        }
    }

    #endregion

    #region Implementation of INodeReference

    /// <inheritdoc/>
    public virtual IEnumerable<NodeType> GetReferenceTypes()
    {
        if (_refTypes == null) yield break;
        foreach (var t in _refTypes)
            yield return t;
    }

    #endregion
    
    #region Implementation of IDispse
    
    /// <summary>
    /// Release ref
    /// </summary>
    public void Dispose() => UnloadType();
    
    #endregion
}

/// <summary>
/// Represents the value schema type
/// </summary>
public abstract class ValueType : NodeType, IValueTypeAccess
{
    #region Fields
    
    private ConcurrentDictionary<IValueTypeAccess, FunctionType>? _isAssignableTo;

    #endregion
    
    #region Properties
    
    /// <summary>
    /// Gets the constraints
    /// </summary>
    public IEnumerable<IConstraintProperty> Constraints => GetProperties<IConstraintProperty>().Reverse();

    /// <summary>
    /// The array type
    /// </summary>
    public ArrayType? ArrayType { get; internal set; }
    
    #endregion
    
    #region Override Methods

    /// <summary>
    /// Used by unknown objects
    /// </summary>
    public override void AddUsedBy<T>(T usedBy)
    {
        switch (usedBy)
        {
            // check compatibles, rare but important
            case FunctionType { Args.Length: 1, Converter: true } func 
                when func.Args[0].ValueType == this && 
                     !IsAssignableTo(func.Return) && 
                     func.GetProperty<Converter>() != null:
                // Means this type can be converted to func.ReturnNode via func
                _isAssignableTo ??= [];
                _isAssignableTo.TryAdd(func.Return, func);
                break;
            case ArrayType arr when Name.Equals(arr.Element?.Name, StringComparison.OrdinalIgnoreCase):
                ArrayType ??= arr;
                break;
        }
        base.AddUsedBy(usedBy);
    }

    /// <summary>
    /// Remove a ref from another node
    /// </summary>
    public override void RemoveUsedBy<T>(T usedBy)
    {
        if (usedBy is FunctionType func && func.Return is not null
            && _isAssignableTo != null
            && _isAssignableTo.TryGetValue(func.Return, out var f) && f == func)
        {
            _isAssignableTo.TryRemove(func.Return, out _);
        }

        if (usedBy != null && usedBy.Equals(ArrayType)) ArrayType = null;
        
        base.RemoveUsedBy(usedBy);
    }
    
    #endregion

    #region Methods

    public virtual IEnumerable<RelationType> GetRelations() 
    {
        yield break; 
    }

    /// <summary>
    /// Gets the csharp type with nullable modifier
    /// </summary>
    public override Type? GetCsharpType(bool nullable = false) => nullable ? Schema?.Type?.GetNullableType() : Schema?.Type;

    /// <summary>
    /// Generate data node from object and validate the value
    /// </summary>
    public async Task<IValueAccess?> ValidateValueAsync(ISchemaContext context, object? value, CancellationToken token = default)
    {
        if (context is not SchemaContext ctx) return null;
        
        IValueAccess? result = null;
        if (value is IValueAccess node)
        {
            if (node.Type == this || IsAssignableTo(node.Type))
                result = node;
            else
                value = node.TryGetValue(out object? v) ? v : null;
        }
        
        // skip validation if node can't set value
        if (result == null)
        {
            result = Create(ctx);
            if (value != null && !result.TrySetValue(value))
                return null;
        }

        // remove un-valid data
        if (result is DataNode n) n.ClearDisplayOnlyNode();

        // constraints
        foreach (IConstraintProperty constraint in Constraints.Where(c => c.HasValue))
        {
            bool? valid = await constraint.ValidateAsync(ctx, result, token).ConfigureAwait(false);
            if (valid.HasValue) result.RecordConstraint(constraint, valid.Value);
        }
        
        return result;
    }

    #endregion
    
    #region Abstract

    /// <summary>
    /// Generate the data node from the node type
    /// </summary>
    public abstract IValueAccess Create(ISchemaContext? context, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders);
        
    #endregion

    #region Virtual
    /// <summary>
    /// Whether the type can be used as data index
    /// </summary>
    public virtual bool IsIndexable => false;

    /// <summary>
    /// Gets value type through path reader
    /// </summary>
    public virtual IValueTypeAccess? GetAccessValueType(string path)
    {
        if (string.IsNullOrEmpty(path)) return this;
        string[] parts = path.Split('.', 2, StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<IValueAccessPathHandler> handlers = (Runtime as SchemaRuntime)?.GetRuntimeItem(typeof(IValueAccessPathHandler)) as IEnumerable<IValueAccessPathHandler> ?? [];
        foreach (var handler in handlers)
        {
            if (handler.Path.Equals(parts[0], StringComparison.OrdinalIgnoreCase))
            {
                IValueTypeAccess? type = handler.GetAccessValueType(this);
                return parts.Length > 1 ? type?.GetAccessValueType(parts[1]) : type;
            }
        }
        return null;
    }

    /// <summary>
    /// Gets access entries
    /// </summary>
    public virtual IEnumerable<Entry<string>> GetAccessEntries()
    {
        yield break;
    }

    /// <summary>
    /// Has sub entries
    /// </summary>
    public virtual bool HasAccessEntries => false;
    
    /// <summary>
    /// The value type is assignable to other value type
    /// </summary>
    public virtual bool IsAssignableTo(IValueTypeAccess other)
        => this == other || 
           other is GenericType ||
           Kind.Equals(NODE_KIND_OBJECT)  || 
           other.Kind.Equals(NODE_KIND_OBJECT) ||
           _isAssignableTo != null && 
           (_isAssignableTo.ContainsKey(other));

    #endregion
}