using SchemaNode.Attribute;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Struct;

/// <summary>
/// 
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_STRUCT_FIELD)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_STRUCT}.{nameof(VariadicEnable)}")]
[Meta<Static>(true)]
[Meta<InVisible>(true)]
[Meta<ReadOnly>(true)]
public sealed class VariadicEnable : Property<bool>;