using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Node;
using SchemaNode.Schema;
using SchemaNode.Utility;
using System.Collections.Immutable;
using SchemaNode.Property.Array;
using SchemaNode.Property.Core;
using SchemaNode.Struct;
using static SchemaNode.Utility.Constant;
using Type = System.Type;
using SchemaNode.Runtime.Interface;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.Runtime;

/// <summary>
/// The in-memory array schema representation
/// </summary>
public sealed class ArrayType: ValueType, IRelationProvider, INodeTypeReLoadHandler
{
    #region Fields

    /// <summary>
    /// The element type node
    /// </summary>
    public ValueType? Element { get; private set; }

    /// <summary>
    /// The primary fields of the array if the element is a struct.
    /// </summary>
    public ImmutableList<string>? Primary { get; private set; }

    /// <summary>
    /// The relations between the fields
    /// </summary>
    private List<RelationType>? _relations;

    #endregion

    #region Implementation

    /// <inheritdoc />
    public override async Task LoadAsync(SchemaContext context, CancellationToken token = default)
    {
        ArraySchema? array = GetProperty<ArrayProperty>()?.Value;
        if (array == null)
        {
            Error = ErrorCodes.NO_DEFINITION;
            return;
        }
        
        // load properties
        Element = !string.IsNullOrWhiteSpace(array.Element) ? await context.GetNodeTypeAsync<ValueType>(array.Element, Generics, GenericParams, token: token).ConfigureAwait(false) : null;
        Primary = GetProperty<Primary>()?.Value?.ToImmutableList();

        if (Element == null)
        {
            Error = ErrorCodes.ARRAY_WRONG_ELEMENT;
            return;
        }

        // Load Relation
        if (IsGeneric) return;
        if (GetProperty<Relations>()?.Value is { Length: > 0 } relations)
        {
            foreach (RelationSchema relation in relations)
            {
                // Gets the target type
                IValueTypeAccess? currentType = GetAccessValueType(relation.Target);
                if (currentType == null) continue;
                
                // Gets the property type
                var kind = (context.Runtime as SchemaRuntime)?.GetSchemaKindByNodeKind(currentType.Kind);
                PropertyType? prop = await context.GetPropertyType(relation.Property, token, kind, SCHEMA_KIND_NODE_STRUCT_FIELD).ConfigureAwait(false);
                if (prop == null) continue;
                
                // Only work for constraint properties
                Type? propType = prop.GetCsharpType();
                if (propType == null) continue;
                
                RelationType relationType = await relation.LoadAsync(context, this, [kind, SCHEMA_KIND_NODE_STRUCT_FIELD], token).ConfigureAwait(false);
                Error ??= relationType.Error;
                
                _relations ??= [];
                _relations.Add(relationType);
            }
        }
    }

    /// <inheritdoc />
    public void OnNodeTypeLoaded(NodeType[] types)
    {
        if (types.Any(t => t == Element))
            this.NotifyReload(types);
    }

    /// <inheritdoc />
    public override void Unload() => _relations = null;

    /// <inheritdoc />
    public override IEnumerable<NodeType> GetReferenceTypes()
    {
        if (Element != null)
            yield return Element;
        
        if (_relations != null)
            foreach (var r in _relations.OfType<INodeReferences>())
                foreach(var node in r.GetReferenceTypes())
                    yield return node;
        
        foreach (NodeType nodeType in base.GetReferenceTypes())
            yield return nodeType;
    }

    /// <inheritdoc />
    public override IValueTypeAccess? GetAccessValueType(string path)
    {
        IValueTypeAccess? g = base.GetAccessValueType(path);
        if (g != null) return g;
        
        if (path.Equals(ARRAY_PREVIOUS, StringComparison.OrdinalIgnoreCase)) return this;
        string[] paths = path.Split('.', 2, StringSplitOptions.RemoveEmptyEntries);
        if (paths[0] != ARRAY_ELEMENT) return null;
        return paths.Length <= 1 ? Element : Element?.GetAccessValueType(paths[1]);
    }

    /// <inheritdoc />
    public override IEnumerable<Entry<string>> GetAccessEntries()
    {
        // previous
        yield return new Entry<string> { Value = ARRAY_PREVIOUS };

        if (Element == null) yield break;
        
        // element
        yield return new Entry<string> { Value = ARRAY_ELEMENT, HasChildren = Element?.HasAccessEntries };
    }

    /// <inheritdoc />
    public override bool HasAccessEntries => Element?.HasAccessEntries ?? false;

    /// <inheritdoc />
    public override bool IsAssignableTo(IValueTypeAccess other)
    {
        if (base.IsAssignableTo(other)) return true;
        if (other is not ArrayType array) return false;
        return Element == array.Element || Element != null && array.Element != null && Element.IsAssignableTo(array.Element);
    }

    /// <inheritdoc />
    public override IValueAccess Create(ISchemaContext? context, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders)
    {
        var nodeType = (context as SchemaContext)?.FullMode == true
            ? DataNodeTypeResolver.GetArrayNodeType(Schema, Element?.SchemaRef)
            : null;

        if (nodeType is not null)
            return DataNode.CreateNode(context, this, nodeType, value, parent, propertyProviders);

        return Element is EnumType
            ? new EnumArrayNode(context, this, value, parent, propertyProviders)
            : new ArrayNode(context, this, value, parent, propertyProviders);
    }

    /// <inheritdoc />
    public override IEnumerable<RelationType> GetRelations() => _relations ?? [];

    /// <summary>
    /// Gets the csharp type with nullable modifier
    /// </summary>
    public override Type? GetCsharpType(bool nullable = false)
    {
        Type? eleType = Element?.GetCsharpType(false) ?? typeof(object);
        if (eleType.IsAssignableTo(typeof(IValueAccess))) return typeof(ArrayNode);

        Type type = base.GetCsharpType(false) ?? typeof(List<>);
        return type.IsGenericTypeDefinition ? type.MakeGenericType(eleType) : type;
    }
 

    #endregion

    #region Method

    /// <summary>
    /// Get unique key for object
    /// </summary>
    public string[]? GetPrimaryKeys<T>(IDictionary<string, T> obj)
    {
        if (Primary == null || Primary.Count == 0 || Element is not StructType @struct)
            return null;

        string[] keys = new string[Primary.Count];
        for (var index = 0; index < Primary.Count; index++)
        {
            var p = Primary[index];
            StructFieldType? fld = @struct.GetField(p);
            if (fld == null) return null;

            if (obj.TryGetValue(p, out T? objValue) && objValue?.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                keys[index] = str;
            }
            else
            {
                return null;
            }
        }
        return keys;
    }
    
    public string[]? GetPrimaryKeys(IValueAccess obj)
    {
        if (Primary == null || Primary.Count == 0 || Element is not StructType @struct)
            return null;

        string[] keys = new string[Primary.Count];
        for (var index = 0; index < Primary.Count; index++)
        {
            var p = Primary[index];
            StructFieldType? fld = @struct.GetField(p);
            if (fld == null) return null;

            if (obj.GetAccessValue(p) is {} objValue && objValue.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                keys[index] = str;
            }
            else
            {
                return null;
            }
        }
        return keys;
    }

    /// <summary>
    /// Gets the unique key for the object with separator, returns null if any of the primary keys is missing or empty
    /// </summary>
    public string? GetPrimaryKey<T>(IDictionary<string, T> obj, string sep = "|")
    {
        if (Primary == null || Primary.Count == 0 || Element is not StructType @struct)
            return null;

        string[] keys = new string[Primary.Count];
        for (var index = 0; index < Primary.Count; index++)
        {
            var p = Primary[index];
            StructFieldType? fld = @struct.GetField(p);
            if (fld == null) return null;

            if (obj.TryGetValue(p, out T? objValue) && objValue?.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                keys[index] = str;
            }
            else
            {
                return null;
            }
        }
        return string.Join(sep, keys);
    }
    
    public string? GetPrimaryKey(IValueAccess obj, string sep = "|")
    {
        if (Primary == null || Primary.Count == 0 || Element is not StructType @struct)
            return null;

        string[] keys = new string[Primary.Count];
        for (var index = 0; index < Primary.Count; index++)
        {
            var p = Primary[index];
            StructFieldType? fld = @struct.GetField(p);
            if (fld == null) return null;

            if (obj.GetAccessValue(p) is {} objValue && objValue.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                keys[index] = str;
            }
            else
            {
                return null;
            }
        }
        return string.Join(sep, keys);
    }

    #endregion
    
    #region Property
    
    /// <summary>
    /// Gets the property with the given type
    /// </summary>
    public override T? GetProperty<T>() where T : class 
        => base.GetProperty<T>() ?? Runtime?.GetSchemaKindProperty<T>(SchemaKind);

    /// <summary>
    /// Gets the properties with the given type
    /// </summary>
    public override IEnumerable<T> GetProperties<T>()
        => this.JoinProperties(base.GetProperties<T>(), Runtime?.GetSchemaKindProperties<T>(SchemaKind));
    
    #endregion
}
