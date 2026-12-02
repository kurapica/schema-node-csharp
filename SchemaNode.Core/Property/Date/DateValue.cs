using SchemaNode.Attribute;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Date;

/// <summary>
/// The date value constraint
/// </summary>
[Meta<Alias>("date")]
[Meta<ForSchema>(SCHEMA_KIND_NODE_DATE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_DATE}.valid")]
[Meta<Default>(true)]
[Meta<InVisible>(true)] // root only
[Meta<Static>(true)]
public sealed class DateValue : Property<bool>, IConstraintProperty;