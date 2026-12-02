using SchemaNode.Context;
using SchemaNode.Attribute;
using SchemaNode.Node;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.String;

[Meta<Alias>("lowlimit")]
[Meta<ForSchema>(SCHEMA_KIND_NODE_STRING, SCHEMA_KIND_NODE_STRING_DEFINE, SCHEMA_KIND_NODE_STRING_USAGE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_STRING}.lowlimit")]
public sealed class LowLimitString : Property<long>, IConstraintProperty
{
    public bool? ValidateString(SchemaContext context, StringNode node)
    {
        if (!HasValue || node.IsEmpty) return null;
        return (node.GetValue<string>() ?? string.Empty).Length >= Value;
    }
}