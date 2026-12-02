using SchemaNode.Attribute;
using SchemaNode.Property.Common;
using SchemaNode.Property.Property;
using SchemaNode.Schema;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Core;

/// <summary>
/// The entry source to provider cascade entry list
/// </summary>
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_CORE}.entrysource")]
[Meta<PropertyValueType>($"{NS_SYSTEM_SCHEMA_FUNC_CALL}<{NS_SYSTEM_SCHEMA_FUNC}.entrysource>")]
public sealed class EntrySource : FuncCallProperty;

/// <summary>
/// The entry root argument
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_FUNC_ARG)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_CORE}.entryroot")]
[Meta<Static>(true)]
[Meta<ReadOnly>(true)]
[Meta<InVisible>(true)]
public sealed class EntryRoot : Property<bool>;

/// <summary>
/// The entry source version, used to notify the view to rebuild the options
/// </summary>
public sealed class EntrySourceVersion : Property<long>;