using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Property.Record;
using SchemaNode.Property.String;
using SchemaNode.Property.Struct;
using SchemaNode.Runtime;
using SchemaNode.Service;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;
using NodeKind = SchemaNode.Property.Record.NodeKind;
using NodeType = SchemaNode.Property.Core.NodeType;
using SchemaType = SchemaNode.Property.Core.SchemaType;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.Schema;

/// <summary>
/// The property schema
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_PROPERTY, SCHEMA_KIND_ORDER_PROP)]
[Meta<NodeKind>(NODE_KIND_PROPERTY, SCHEMA_KIND_ORDER_PROP)]
[Meta<SchemaGenerator>(typeof(PropertyGenerator))]
[Meta<NodeType>(typeof(Runtime.PropertyType))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_PROPERTY)]
[Meta<Append>(typeof(Relations))]
[Meta<TypeProvider>(nameof(Type))]
public class PropertySchema: PropertyOwner
{
    /// <summary>
    /// The property name, such as "upLimit", "lowLimit", "pattern", etc.
    /// </summary>
    [Meta<UpLimitString>(PRIMARY_KEY_MAX_LEN)]
    public string Property { get; set; } = string.Empty;

    /// <summary>
    /// The value type, null means use the target node type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// The schema kinds that this property applies to
    /// </summary>
    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.kind")]
    public string[] ForSchemas { get; set; } = [];
}

/// <summary>
/// Declare the "property" property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_PROPERTY)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_PROPERTY}.{NODE_KIND_PROPERTY}")]
[Meta<ReadOnly>(true)]
[Meta<NoInherit>(true)]
[Relation<Visible, Relation.Call>(NODE_KIND_PROPERTY, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_PROPERTY)]
public sealed class PropertyProperty : Property<PropertySchema>
{
    /// <inheritdoc/>
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not PropertyProperty { Value: {} propertySchema }) return false;
        if (Value is not { } value)
        {
            SetValue(propertySchema);
            return true;
        }
        value.CombineProperties(propertySchema, runtime, SCHEMA_KIND_NODE_PROPERTY);
        value.ForSchemas = value.ForSchemas.Union(propertySchema.ForSchemas).Distinct().ToArray();
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        return Value?.ToIntrospection(context, SCHEMA_KIND_NODE_PROPERTY)?.ToJsonNode();
    }
}

/// <summary>
/// Represents the property type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_PROPERTY)]
public class PropertyType: AnyType;