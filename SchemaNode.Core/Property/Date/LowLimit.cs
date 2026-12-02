using SchemaNode.Context;
using SchemaNode.Attribute;
using SchemaNode.Node;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Date;

[Meta<Alias>("lowlimit")]
[Meta<ForSchema>(SCHEMA_KIND_NODE_DATE, SCHEMA_KIND_NODE_DATE_DEFINE, SCHEMA_KIND_NODE_DATE_USAGE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_DATE}.lowlimit")]
public sealed class LowLimitDate : Property<DateTimeOffset>, IConstraintProperty
{
    public bool? ValidateDate(SchemaContext context, DateNode node)
    {
        if (!HasValue || node.IsEmpty) return null;
        return node.GetValue<DateTimeOffset>() >= Value;
    }
}