using SchemaNode.Attribute;
using SchemaNode.Property.Common;

namespace SchemaNode.Property.Core;

/// <summary>
/// The primary index
/// </summary>
[Meta<Default>("primary")]
public sealed class PrimaryIndex : OrderProperty<string>;

/// <summary>
/// The unique index
/// </summary>
public sealed class UniqueIndex : OrderProperty<string>;

/// <summary>
/// The index
/// </summary>
public sealed class Index : OrderProperty<string>;
