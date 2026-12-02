using SchemaNode.Attribute;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Decimal;

/// <summary>
/// The decimal value constraint
/// </summary>
[Meta<Alias>("decimal")]
[Meta<ForSchema>(SCHEMA_KIND_NODE_DECIMAL)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_DECIMAL}.valid")]
[Meta<Default>(true)]
[Meta<InVisible>(true)] // root only
[Meta<Static>(true)]
public sealed class DecimalValue : Property<bool>, IConstraintProperty;