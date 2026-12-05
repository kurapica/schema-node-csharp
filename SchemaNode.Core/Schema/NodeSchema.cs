using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Property.String;
using SchemaNode.Property.Struct;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Scalar;
using SchemaNode.Struct;
using SchemaNode.Utility;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using static SchemaNode.Utility.Constant;
using SchemaKind =  SchemaNode.Property.Record.SchemaKind;
using String = SchemaNode.Scalar.String;
using Type = System.Type;
// ReSharper disable NotAccessedPositionalProperty.Global
// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.Schema;

/// <summary>
/// The schema container node, which can contain other nodes, such as scalar, struct, enum, array, etc.
/// </summary>
[Meta<EntryMeta>(typeof(NodeSchema))]
[Meta<SchemaKind>(SCHEMA_KIND_NODE, SCHEMA_KIND_ORDER_NODE)]
[Meta<Append>(typeof(Display), typeof(Description))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_NODE}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE)]
public sealed class NodeSchema: PropertyOwner, IErrorProvider
{
    /// <summary>
    /// The namespace which includes the schema
    /// </summary>
    [Meta<PrimaryIndex>(0)]
    [Meta<SchemaType>(typeof(NamespaceType))]
    [Relation<ReadOnly, Call>(NODE_SELF, $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.notempty)}", $"@{nameof(Name)}")]
    public string? Namespace { get; set; }
    
    /// <summary>
    /// The schema name
    /// </summary>
    [Meta<PrimaryIndex>(1)]
    [Meta<SchemaType>(typeof(Identifier))]
    [Meta<Immutable>(true)]
    public string Name { get; set; } = null!;
    
    /// <summary>
    /// The full namespace name
    /// </summary>
    [SchemaIgnore]
    [JsonIgnore]
    public string FullName => $"{Namespace}.{Name}".Trim('.');
    
    /// <summary>
    /// The node kind
    /// </summary>
    [Meta<SchemaType>(typeof(NodeKind))]
    [Meta<Immutable>(true)]
    public string Kind { get; set; } = null!;
          
    /// <summary>
    /// The sub schemas (for namespace schemas)
    /// </summary>
    [SchemaIgnore]
    public NodeSchema[]? Schemas { get; set; }

    /// <summary>
    /// The error status
    /// </summary>
    [SchemaIgnore]
    public string? Error { get; set; }

    /// <summary>
    /// The compatible types
    /// </summary>
    [SchemaIgnore]
    public CompatibleSchema[]? Compatibles { get; set; }
    
    /// <summary>
    /// Used by other node schemas
    /// </summary>
    [SchemaIgnore]
    public string[]? UsedBy { get; set; }
    
    /// <summary>
    /// The C# type of the schema
    /// </summary>
    [SchemaIgnore]
    [JsonIgnore]
    public Type? Type { get; internal set; }
    
    /// <summary>
    /// The C# equivalent types
    /// </summary>
    [SchemaIgnore]
    [JsonIgnore]
    public IReadOnlyList<Type>? Equivalents { get; internal set; }
    
    /// <summary>
    /// The schema provider
    /// </summary>
    [SchemaIgnore]
    [JsonIgnore]
    internal Type? Provider { get; set; }
    
    /// <summary>
    /// The schema load state
    /// </summary>
    [SchemaIgnore]
    [JsonIgnore]
    internal SchemaLoadState? LoadState { get; set; }
    
    /// <summary>
    /// Gets the clone
    /// </summary>
    public NodeSchema Clone(ISchemaRuntime? runtime = null, bool withNamespaces = false)
    {
        var nodeSchema = new NodeSchema()
        {
            Name = Name,
            Namespace = Namespace,
            Kind = Kind,
            Type = Type,
            LoadState = LoadState,
        };
        nodeSchema.CombineProperties(this, runtime, SCHEMA_KIND_NODE);

        if (withNamespaces && Kind.Equals(NODE_KIND_NAMESPACE, StringComparison.OrdinalIgnoreCase) && Schemas != null)
            nodeSchema.Schemas = Schemas.Select(x => x.Clone(runtime)).ToArray();
        return nodeSchema;
    }
        
    // Create Node Schema with full name
    internal static NodeSchema Create(ISchemaRuntime runtime, string kind, string name, Type? type = null, string? display = null)
    {
        NodeSchema nodeSchema = new()
        {
            Name = name.GetSchemaName(),
            Namespace = name.GetNamespace(),
            Kind = kind,
            Type = type
        };
        nodeSchema.SetProperty<Display, LocaleString>(display ?? type?.GetSummaryFromXmlDoc() ?? name);

        // Description from Locale File
        string key = ($"{name}.{nameof(Description)}").ToLowerInvariant();
        if (Locale.Exist(key))
            nodeSchema.SetProperty<Description, LocaleString>(key);

        // Install properties from type
        if (type is not null)
            foreach (IProperty prop in type.GetMetaPropertiesForSchema<IProperty>(runtime, SCHEMA_KIND_NODE))
                nodeSchema.SetProperty(prop);
        return nodeSchema;
    }

    // Create Node Schema with split namespace and name
    internal static NodeSchema Create(ISchemaRuntime runtime, string kind, string @namespace, string name, Type? type = null, string? display = null)
        => Create(runtime, kind, $"{@namespace}.{name}".Trim('.'), type, display);


    /// <summary>
    /// Convert to Introspection
    /// </summary>
    internal override PropertyOwner? ToIntrospection(ISchemaContext context, string? kind = null)
    {
        var introspection = base.ToIntrospection(context, kind) as NodeSchema;
        if (Kind.Equals(NODE_KIND_NAMESPACE, StringComparison.OrdinalIgnoreCase) && context is SchemaContext ctx && ctx.GetNodeTypeAsync(FullName).ConfigureAwait(false).GetAwaiter().GetResult() is Runtime.NamespaceType ns) 
            introspection!.Schemas = ns.GetNodeSchemas().Select(x => {
                var subNode = new NodeSchema()
                {
                    Name = x.Name,
                    Namespace = x.Namespace,
                    Kind = x.Kind,
                };
                subNode.ForceSetProperty<Display, JsonNode>(x.GetProperty<Display>()?.ToIntrospection(context) ?? "");
                subNode.ForceSetProperty<Description, JsonNode>(x.GetProperty<Description>()?.Value?.ToString(context) ?? "");
                return subNode;
            }).ToArray()!;
        return introspection;
    }
}

/// <summary>
/// Represents the namespace type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_NODE}.type")]
[Meta<UpLimitString>(PRIMARY_KEY_MAX_LEN)]
[Meta<EntrySource>($"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Function.Reflect.Type.gettypeentries)}", NODE_SELF)]
public class AnyType: String;

/// <summary>
/// Represents the value type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_NODE}.valuetype")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_VALUE_KIND, NODE_SELF)]
public class ValueType : AnyType;

/// <summary>
/// The compatible schema record
/// </summary>
/// <param name="To">The compatible type</param>
/// <param name="Convert">The convert function</param>
public sealed record CompatibleSchema(string To, string Convert);

internal static class NodeSchemaExtensions
{
    /// <summary>
    /// Loading properties for node schemas
    /// </summary>
    internal static async Task<(Runtime.NodeType[] RefTypes, string? Error)>
        LoadPropertiesAsync(this PropertyOwner schema, SchemaContext context, IEnumerable<IProperty> properties, Runtime.ValueType? ownerType = null, CancellationToken token = default)
    {
        List<Runtime.NodeType> refTypes = [];
        string? error = null;
        
        foreach (IProperty prop in properties)
        {
            if (prop is ILoadableProperty loadableProp)
            {
                await loadableProp.LoadAsync(context, ownerType, token).ConfigureAwait(false);
                if (prop is IErrorProvider err)
                    error ??= err.Error;
            }

            if (prop is ITypeRefProperty refProp)
            {
                foreach (string name in refProp.GetRefTypes())
                {
                    var node = !string.IsNullOrWhiteSpace(name) ? await context.GetNodeTypeAsync(name, token: token).ConfigureAwait(false) : null;
                    if (node != null)
                    {
                        refTypes.Add(node);
                    }
                    else
                    {
                        error ??= ErrorCodes.WRONG_REF_TYPE;
                    }
                }
            }
        }
        
        return (refTypes.ToArray(), error);
    }
}