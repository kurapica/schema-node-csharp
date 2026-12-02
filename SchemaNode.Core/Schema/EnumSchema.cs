using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Enum;
using SchemaNode.Property.Property;
using SchemaNode.Property.Struct;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Service;
using SchemaNode.Struct;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;
using NodeKind = SchemaNode.Property.Record.NodeKind;
using NodeType = SchemaNode.Property.Core.NodeType;
using NodeValueKind = SchemaNode.Property.Record.NodeValueKind;
using RuntimeEnumType = SchemaNode.Runtime.EnumType;
using SchemaKind =  SchemaNode.Property.Record.SchemaKind;
using SchemaType = SchemaNode.Property.Core.SchemaType;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.Schema;

/// <summary>
/// The enum kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_ENUM, SCHEMA_KIND_ORDER_ENUM)]
[Meta<NodeKind>(NODE_KIND_ENUM, SCHEMA_KIND_ORDER_ENUM)]
[Meta<NodeValueKind>(NODE_KIND_ENUM, SCHEMA_KIND_ORDER_ENUM)]
[Meta<NodeType>(typeof(RuntimeEnumType))]
[Meta<SchemaUsage>(typeof(EnumUsage))]
[Meta<SchemaGenerator>(typeof(EnumGenerator))]
[Meta<Append>(typeof(EntrySource), typeof(Default), typeof(BlackList), typeof(WhiteList), typeof(Valid))]
[Meta<EnumValue>(true)]
public sealed class EnumKind;

/// <summary>
/// The enum schema
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_ENUM_DEFINE, SCHEMA_KIND_ORDER_ENUM)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_ENUM}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_ENUM_DEFINE)]
public sealed class EnumSchema : PropertyOwner
{
    /// <summary>
    /// The enum value type
    /// </summary>
    public EnumValueType Type { get; set; }
    
    /// <summary>
    /// The cascades of the enum value
    /// </summary>
    [Relation<InVisible, Call>(NODE_SELF, NS_SYSTEM_LOGIC_EQ, $"@{nameof(Type)}", EnumValueType.Flags)]
    public LocaleString[]? Cascade { get; set; }

    /// <summary>
    /// The enum values
    /// </summary>
    [Relation<Immutable, Assign>($"{nameof(Values)}.{ARRAY_ELEMENT}.{nameof(Entry<string>.Value)}", true)]
    [Relation<OverrideType, Call>($"{nameof(Values)}.{ARRAY_ELEMENT}.{nameof(Entry<string>.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.getvaluetype)}", $"@{nameof(Type)}")]
    [Relation<Default, Call>($"{nameof(Values)}.{ARRAY_ELEMENT}.{nameof(Entry<string>.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.getdefaultentryvalue)}", $"@{nameof(Type)}", $"@{nameof(Values)}.{ARRAY_PREVIOUS}")]
    public Entry<string>[] Values { get; set; } = [];
}

/// <summary>
/// The enum use setting
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_ENUM_USAGE, SCHEMA_KIND_ORDER_ENUM)]
[Meta<Append>(typeof(Default), typeof(BlackList), typeof(WhiteList))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_ENUM}.usage")]
[Meta<Attach>(SCHEMA_KIND_NODE_ENUM_USAGE)]
[Relation<WhiteList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WhiteList)}")]
[Relation<BlackList, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
[Relation<Root, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Root)}")]
[Relation<LeafOnly, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(LeafOnly)}")]
[Relation<CascadeDepth, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(CascadeDepth)}")]
[Relation<SingleFlag, Call>(nameof(Default), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(SingleFlag)}")]
[Relation<Root, Call>(nameof(BlackList), $"{NS_SYSTEM_INTRINSIC}.assign", $"@{nameof(Root)}")]
[Relation<CascadeDepth, Call>(nameof(BlackList), $"{NS_SYSTEM_INTRINSIC}.assign", $"@{nameof(CascadeDepth)}")]
[Relation<BlackList, Call>(nameof(WhiteList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(BlackList)}")]
[Relation<Root, Call>(nameof(WhiteList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Root)}")]
[Relation<CascadeDepth, Call>(nameof(WhiteList), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(CascadeDepth)}")]
[Relation<Visible, Call>(nameof(Root), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.hascascade)}", TYPE_PROVIDER)]
[Relation<InVisible, Call>(nameof(Root), $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.le)}", $"@{nameof(CascadeDepth)}", 1L)]
[Relation<OverrideType, Call>(nameof(Root), $"{NS_SYSTEM_SCHEMA_REFLECT_ARRAY}.{nameof(Function.Reflect.Array.getarrayelement)}", TYPE_PROVIDER)]
[Relation<CascadeDepth, Call>(nameof(Root), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.getcascade)}", TYPE_PROVIDER, $"@{nameof(CascadeDepth)}", -1L)]
[Relation<EntrySource, Assign>(nameof(CascadeDepth), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.getcascades)}", TYPE_PROVIDER)]
[Relation<Visible, Call>(nameof(LeafOnly), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.hascascade)}", TYPE_PROVIDER)]
[Relation<Visible, Call>(nameof(SingleFlag), $"{NS_SYSTEM_SCHEMA_REFLECT_ENUM}.{nameof(Function.Reflect.Enum.isenumvaluetype)}", TYPE_PROVIDER, EnumValueType.Flags)]
public sealed class EnumUsage;

/// <summary>
/// Declare enum property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_ENUM)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_ENUM}.{NODE_KIND_ENUM}")]
[Meta<NoInherit>(true)]
[Relation<Visible, Call>(NODE_KIND_ENUM, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_ENUM)]
public sealed class EnumProperty : Property<EnumSchema>
{
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not EnumProperty { Value: {} otherSchema })  return false;
        if (Value is not { } schema)
        {
            SetValue(otherSchema);
            return true;
        }

        if (schema.Cascade is { Length: > 0 })
        {
            for (int i = 0; i < schema.Cascade.Length; i++)
            {
                var cascade = schema.Cascade[i];
                var otherCascade = otherSchema.Cascade?.ElementAtOrDefault(i);
                if (otherCascade is null) break;
                cascade.Concat(otherCascade);
            }
        }
        
        foreach (var value in schema.Values)
        {
            var otherValue = otherSchema.Values?.FirstOrDefault(o => o.Value.Equals(value.Value, StringComparison.OrdinalIgnoreCase));
            if (otherValue is null) break;
            value.CombineProperties(otherValue, runtime, SCHEMA_KIND_NODE_ENTRY);
        }

        schema.CombineProperties(otherSchema, runtime, SCHEMA_KIND_NODE_ENUM);
        SetValue(schema);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        return Value?.ToIntrospection(context, SCHEMA_KIND_NODE_ENUM)?.ToJsonNode();
    }
}

/// <summary>
/// Represents the enum type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_ENUM}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_ENUM)]
public class EnumType: ValueType;