using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Node;
using SchemaNode.Property.Property;
using SchemaNode.Property.Core;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Enum;

/// <summary>
/// Don't allow flags enum value combination.
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_ENUM, SCHEMA_KIND_NODE_ENUM_USAGE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_ENUM}.{nameof(SingleFlag)}")]
public sealed class SingleFlag : Property<bool>, IConstraintProperty
{
    public bool? ValidateEnum(SchemaContext context, EnumNode node)
    {
        if (!Value || node.IsEmpty) return null;

        // single flag means only one bit should be set
        if (node.TryGetValue<long>(out var val))
            return val != 0 && (val & (val - 1)) == 0;

        return null;
    }
}
