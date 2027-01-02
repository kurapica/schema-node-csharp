using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Int;
using SchemaNode.Property.Property;
using SchemaNode.Property.Record;
using SchemaNode.Property.Struct;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;
using NodeType = SchemaNode.Property.Core.NodeType;
using NodeValueKind = SchemaNode.Property.Record.NodeValueKind;

namespace SchemaNode.Schema;

/// <summary>
/// The int schema kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_INT, SCHEMA_KIND_ORDER_INT)]
[Meta<NodeKind>(NODE_KIND_INT, SCHEMA_KIND_ORDER_INT)]
[Meta<NodeValueKind>(NODE_KIND_INT, SCHEMA_KIND_ORDER_INT)]
[Meta<NodeType>(typeof(Runtime.IntType))]
[Meta<SchemaUsage>(typeof(IntUsage))]
[Meta<Append>(typeof(EntrySource), typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Unit), typeof(Error), typeof(StackUpLimit), typeof(Valid))]
[Meta<IntValue>(true)]
public sealed class IntKind;

/// <summary>
/// The int define schema
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_INT_DEFINE, SCHEMA_KIND_ORDER_INT)]
[Meta<Append>(typeof(EntrySource), typeof(Unit), typeof(Error), typeof(Valid))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_INT}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_INT_DEFINE)]
[Meta<EntrySourceProvider>($"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Function.Reflect.Type.getselfaccessentries)}")]
[Meta<AccessValueTypeProvider>($"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Base)}")]
public sealed class IntSchema : ScalarSchema
{
    /// <summary>
    /// The base int schema to inherit from
    /// </summary>
    [Meta<SchemaType>(typeof(IntType))]
    public override string? Base { get; set; }
}

/// <summary>
/// The int usage
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_INT_USAGE, SCHEMA_KIND_ORDER_INT)]
[Meta<Append>(typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Unit), typeof(Error), typeof(StackUpLimit))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_INT}.usage")]
[Meta<Attach>(SCHEMA_KIND_NODE_INT_USAGE)]
[Relation<WhiteList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WhiteList)}")]
[Relation<BlackList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
public sealed class IntUsage;

/// <summary>
/// Declare int property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_INT)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_INT}.{NODE_KIND_INT}")]
[Meta<NoInherit>(true)]
[Relation<Visible, Call>(NODE_KIND_INT, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_INT)]
public sealed class IntProperty : Property<IntSchema>
{
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not StringProperty { Value: { } otherSchema }) return false;
        if (Value is not { } selfSchema)
        {
            SetValue(otherSchema);
            return true;
        }

        selfSchema.CombineProperties(otherSchema, runtime, SCHEMA_KIND_NODE_INT);
        SetValue(selfSchema);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        return Value?.ToIntrospection(context, SCHEMA_KIND_NODE_INT)?.ToJsonNode();
    }
}

/// <summary>
/// Represents the int scalar type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_INT}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_INT)]
public class IntType : ValueType;
