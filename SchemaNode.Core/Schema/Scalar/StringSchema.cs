using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Enum;
using SchemaNode.Property.Property;
using SchemaNode.Property.Record;
using SchemaNode.Property.String;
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
/// The string schema kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_STRING, SCHEMA_KIND_ORDER_STRING)]
[Meta<NodeKind>(NODE_KIND_STRING, SCHEMA_KIND_ORDER_STRING)]
[Meta<NodeValueKind>(NODE_KIND_STRING, SCHEMA_KIND_ORDER_STRING)]
[Meta<NodeType>(typeof(Runtime.StringType))]
[Meta<SchemaUsage>(typeof(StringUsage))]
[Meta<Append>(typeof(EntrySource), typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Root), typeof(LeafOnly), typeof(Unit), typeof(Error), typeof(Valid), typeof(CascadeDepth))]
[Meta<StringValue>(true)]
public sealed class StringKind;

/// <summary>
/// The string define schema
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_STRING_DEFINE, SCHEMA_KIND_ORDER_STRING)]
[Meta<Append>(typeof(EntrySource), typeof(Unit), typeof(Error), typeof(Valid))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_STRING}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_STRING_DEFINE)]
[Meta<EntrySourceProvider>($"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Function.Reflect.Type.getselfaccessentries)}")]
[Meta<AccessValueTypeProvider>($"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Base)}")]
public sealed class StringSchema : ScalarSchema
{
    /// <summary>
    /// The base string schema to inherit from
    /// </summary>
    [Meta<SchemaType>(typeof(StringType))]
    public override string? Base { get; set; }
}

/// <summary>
/// The string use settings
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_STRING_USAGE, SCHEMA_KIND_ORDER_STRING)]
[Meta<Append>(typeof(AsSuggest), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Root), typeof(LeafOnly), typeof(Unit), typeof(Error))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_STRING}.usage")]
[Meta<Attach>(SCHEMA_KIND_NODE_STRING_USAGE)]
[Relation<WhiteList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WhiteList)}")]
[Relation<BlackList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
[Relation<Root, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Root)}")]
[Relation<LeafOnly, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(LeafOnly)}")]
[Relation<Root, Call>(nameof(BlackList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Root)}")]
[Relation<Root, Call>(nameof(WhiteList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Root)}")]
[Relation<BlackList, Call>(nameof(WhiteList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
[Relation<Visible, Call>(nameof(Root), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.hascascade)}", TYPE_PROVIDER)]
[Relation<OverrideType, Call>(nameof(Root), $"{NS_SYSTEM_SCHEMA_REFLECT_ARRAY}.{nameof(Function.Reflect.Array.getarrayelement)}", TYPE_PROVIDER)]
[Relation<Visible, Call>(nameof(LeafOnly), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.hascascade)}", TYPE_PROVIDER)]
public sealed class StringUsage;

/// <summary>
/// Declare string property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_STRING)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_STRING}.{NODE_KIND_STRING}")]
[Meta<NoInherit>(true)]
[Relation<Visible, Call>(NODE_KIND_STRING, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_STRING)]
public sealed class StringProperty : Property<StringSchema>
{
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not StringProperty { Value: { } otherSchema }) return false;
        if (Value is not { } selfSchema)
        {
            SetValue(otherSchema);
            return true;
        }

        selfSchema.CombineProperties(otherSchema, runtime, SCHEMA_KIND_NODE_STRING);
        SetValue(selfSchema);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        return Value?.ToIntrospection(context, SCHEMA_KIND_NODE_STRING)?.ToJsonNode();
    }
}

/// <summary>
/// Represents the string scalar type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_STRING}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_STRING)]
public class StringType : ValueType;
