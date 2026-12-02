using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Node;
using SchemaNode.Property.Common;
using SchemaNode.Property.Property;
using SchemaNode.Property.Core;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Enum;

[Meta<Alias>(NODE_KIND_ENUM)]
[Meta<ForSchema>(SCHEMA_KIND_NODE_ENUM)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_ENUM}.valid")]
[Meta<Default>(true)]
[Meta<InVisible>(true)] // root only
[Meta<Static>(true)]
public sealed class EnumValue : Property<bool>, IConstraintProperty
{
    public override bool HasValue => true;

    public async Task<bool?> ValidateEnumAsync(SchemaContext context, EnumNode node, CancellationToken token = default)
    {
        if (node.IsEmpty) return null;
        var type = (node.Type as Runtime.EnumType)!;
        return type.Type == EnumValueType.Flags
            ? node.TryGetValue(out long flagsValue) && flagsValue >= 0 && flagsValue <= type.MaxFlags
            : await type.GetEnumEntryAccessAsync(context, node.GetValue<string>(), token: token).ConfigureAwait(false) is { Length: > 0};
    }
}