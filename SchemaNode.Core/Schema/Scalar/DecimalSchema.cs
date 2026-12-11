using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Decimal;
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
/// The decimal kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_DECIMAL, SCHEMA_KIND_ORDER_DECIMAL)]
[Meta<NodeKind>(NODE_KIND_DECIMAL, SCHEMA_KIND_ORDER_DECIMAL)]
[Meta<NodeValueKind>(NODE_KIND_DECIMAL, SCHEMA_KIND_ORDER_DECIMAL)]
[Meta<NodeType>(typeof(Runtime.DecimalType))]
[Meta<SchemaUsage>(typeof(DecimalUsage))]
[Meta<Append>(typeof(EntrySource), typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Unit), typeof(Error), typeof(StackUpLimit), typeof(Valid))]
[Meta<DecimalValue>(true)]
public sealed class DecimalKind;

/// <summary>
/// The decimal definition
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_DECIMAL_DEFINE, SCHEMA_KIND_ORDER_DECIMAL)]
[Meta<Append>(typeof(EntrySource), typeof(Unit), typeof(Error), typeof(Valid))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_DECIMAL}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_DECIMAL_DEFINE)]
public sealed class DecimalSchema : ScalarSchema
{
    /// <summary>
    /// The base decimal schema to inherit from
    /// </summary>
    [Meta<SchemaType>(typeof(DecimalType))]
    public override string? Base { get; set; }
}

/// <summary>
/// The decimal usage
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_DECIMAL_USAGE, SCHEMA_KIND_ORDER_DECIMAL)]
[Meta<Append>(typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Unit), typeof(Error), typeof(StackUpLimit))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_DECIMAL}.usage")]
[Meta<Attach>(SCHEMA_KIND_NODE_DECIMAL_USAGE)]
[Relation<WhiteList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WhiteList)}")]
[Relation<BlackList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
public sealed class DecimalUsage;

/// <summary>
/// Declare decimal property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_DECIMAL)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_DECIMAL}.{NODE_KIND_DECIMAL}")]
[Meta<NoInherit>(true)]
[Relation<Visible, Call>(NODE_KIND_DECIMAL, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_DECIMAL)]
public sealed class DecimalProperty : Property<DecimalSchema>
{
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not StringProperty { Value: { } otherSchema }) return false;
        if (Value is not { } selfSchema)
        {
            SetValue(otherSchema);
            return true;
        }

        selfSchema.CombineProperties(otherSchema, runtime, SCHEMA_KIND_NODE_DECIMAL);
        SetValue(selfSchema);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        return Value?.ToIntrospection(context, SCHEMA_KIND_NODE_DECIMAL)?.ToJsonNode();
    }
}

/// <summary>
/// Represents the decimal scalar type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_DECIMAL}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_DECIMAL)]
public class DecimalType : ValueType;
