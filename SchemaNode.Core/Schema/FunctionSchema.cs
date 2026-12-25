﻿using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Function;
using SchemaNode.Node;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Property.String;
using SchemaNode.Property.Struct;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Service;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using static SchemaNode.Utility.Constant;
using NodeKind = SchemaNode.Property.Record.NodeKind;
using NodeType = SchemaNode.Property.Core.NodeType;
using Object = SchemaNode.Scalar.Object;
using SchemaKind =  SchemaNode.Property.Record.SchemaKind;

namespace SchemaNode.Schema;

/// <summary>
/// The function schema kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_FUNCTION, SCHEMA_KIND_ORDER_FUNC)]
[Meta<NodeKind>(NODE_KIND_FUNCTION, SCHEMA_KIND_ORDER_FUNC)]
[Meta<NodeType>(typeof(FunctionType))]
[Meta<SchemaGenerator>(typeof(FunctionGenerator))]
[Meta<Append>(typeof(Generics), typeof(Relations))]
public sealed class FunctionKind;

/// <summary>
/// The function schema
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_FUNCTION)]
[Meta<EntrySourceProvider>($"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getaccessentries)}", $"@{nameof(Args)}", $"@{nameof(Exps)}.{ARRAY_PREVIOUS}", false, NODE_SELF)]
[Meta<AccessValueTypeProvider>($"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getaccessvaluetype)}", $"@{nameof(Args)}", $"@{nameof(Exps)}.{ARRAY_PREVIOUS}", NODE_SELF)]
[Meta<KindProvider>(SCHEMA_KIND_NODE_FUNC_ARG)]
[Relation<EntrySource, Assign>($"{nameof(Exps)}.{ARRAY_ELEMENT}.{nameof(FuncExp.Name)}", $"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getreturnfields)}", $"@{nameof(Return)}", $"@{nameof(Args)}", $"@{nameof(Exps)}.{ARRAY_PREVIOUS}")]
[Relation<Default, Call>($"{nameof(Exps)}.{ARRAY_ELEMENT}.{nameof(FuncExp.Return)}", $"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getreturnfieldtype)}", $"@{nameof(Return)}", $"@{nameof(Exps)}.{ARRAY_ELEMENT}.{nameof(FuncExp.Name)}")]
public sealed class FunctionSchema: PropertyOwner
{
    /// <summary>
    /// The return type of the function, T T1 T2 means the generic type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string Return { get; set; } = string.Empty;

    /// <summary>
    /// The function arguments
    /// </summary>
    [Meta<VariadicEnable>(true)]
    public FuncArg[]? Args { get; set; } = [];

    /// <summary>
    /// The function expressions
    /// </summary>
    public FuncExp[] Exps { get; set; } = [];
}

/// <summary>
/// Declare function property for node schema
/// </summary>
[Meta<Alias>(NODE_KIND_FUNCTION)]
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_FUNC}.{NODE_KIND_FUNCTION}")]
[Meta<NoInherit>(true)]
[Relation<Visible, Call>(NODE_KIND_FUNCTION, NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_FUNCTION)]
public sealed class FunctionProperty : Property<FunctionSchema>
{
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other is not FunctionProperty { Value: {} otherSchema })  return false;
        if (Value is not { } schema)
        {
            SetValue(otherSchema);
            return true;
        }

        // Combine argument display
        if (schema.Args != null)
        {
            for (int i = 0; i < schema.Args.Length; i++)
            {
                var arg = schema.Args[i];
                var otherArg = otherSchema.Args?.ElementAtOrDefault(i);
                if (otherArg is null || otherArg.Type != arg.Type) continue;
                arg.CombineProperties(otherArg, runtime, SCHEMA_KIND_NODE_FUNC_ARG);
            }
        }

        schema.CombineProperties(otherSchema, runtime, SCHEMA_KIND_NODE_FUNCTION);
        SetValue(schema);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        if (!HasValue) return null;
        var intro = Value!.ToIntrospection(context, SCHEMA_KIND_NODE_FUNCTION) as FunctionSchema;
        intro!.Args = intro.Args?.Select(p => p.ToIntrospection(context, SCHEMA_KIND_NODE_FUNC_ARG) as FuncArg ?? p).ToArray();
        return intro.ToJsonNode();
    }
}

/// <summary>
/// Represents the function type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_FUNCTION)]
public class FuncType: AnyType;

/// <summary>
/// Represents the validation function type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.valid")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_FUNC_WITH_RETURN, NODE_SELF, NS_SYSTEM_BOOL)]
public class ValidFuncType: FuncType;

/// <summary>
/// Represents the function return value type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.valuetype")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_FUNC_WITH_RETURN, NODE_SELF, $"{NS_SYSTEM_SCHEMA_NODE}.valuetype")]
public class TypeFuncType : FuncType;


/// <summary>
/// Represents the function return entry access list
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.entrysource")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_FUNC_WITH_RETURN, NODE_SELF, $"{NS_SYSTEM_LIST}<{NS_SYSTEM_ENTRY_ACCESS}>")]
public class EntrySourceFuncType : FuncType;

/// <summary>
/// The function argument kind
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_FUNC_ARG, SCHEMA_KIND_ORDER_FUNC_ARG)]
[Meta<Append>(typeof(Display), typeof(Description), typeof(Require), typeof(Default))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.argdefine")]
[Meta<Attach>(SCHEMA_KIND_NODE_FUNC_ARG)]
public sealed class FuncArgDefine;

/// <summary>
/// The function argument information
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_FUNC_ARG_USAGE, SCHEMA_KIND_ORDER_FUNC_ARG)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.arg")]
[Meta<TypeProvider>(nameof(Type))]
[Meta<DataNodeType>(typeof(FuncArgsNode))]
[Meta<Attach>(SCHEMA_KIND_NODE_FUNC_ARG_USAGE)]
public sealed class FuncArg : PropertyOwner
{
    /// <summary>
    /// The argument name
    /// </summary>
    [Meta<PrimaryIndex>]
    [Meta<UpLimitString>(PRIMARY_KEY_MAX_LEN)]
    [Meta<PrimaryIndex>]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The argument type, T T1 T2 means the generic type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string Type { get; set; } = string.Empty;
}

/// <summary>
/// The argument define
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_FUNC_ARG_USAGE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_STRUCT}.argdefineprop")]
[Meta<Unpack>(true)]
public sealed class ArgDefine : Property<FuncArgDefine>;

/// <summary>
/// The function expressions
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.exp")]
public sealed class FuncExp {
    /// <summary>
    /// The expression name
    /// </summary>
    [Meta<UpLimitString>(PRIMARY_KEY_MAX_LEN)]
    [Meta<PrimaryIndex>]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The expression type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string Return { get; set; } = string.Empty;

    /// <summary>
    /// The call function settings
    /// </summary>
    [Relation<Default, Call>($"{nameof(Call)}.{nameof(FuncCall.Return)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(Return)}")]
    public required FuncCall Call { get; set; }
}

/// <summary>
/// The function call 
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_SCHEMA_FUNC_CALL)]
[Meta<Generics>($"T|{NS_SYSTEM_SCHEMA_FUNC}.type")]
[Meta<DataNodeType>(typeof(FuncCallNode))]
public class FuncCall
{
    /// <summary>
    /// The expression type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    [Meta<DisplayOnly>(true)]
    [Meta<InVisible>(true)]
    public string Return { get; set; } = string.Empty;

    /// <summary>
    /// The apply mode
    /// </summary>
    [Relation<WhiteList, Call>(NODE_SELF, $"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getapplymodes)}", $"@{nameof(Return)}")]
    [Meta<Require>(true)]
    public ApplyMode Mode { get; set; } = ApplyMode.Call;

    /// <summary>
    /// The expected function return type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    [Meta<DisplayOnly>(true)]
    [Meta<InVisible>(true)]
    [Relation<Default, Call>(NODE_SELF, $"{NS_SYSTEM_SCHEMA_REFLECT_FUNC}.{nameof(Function.Reflect.Function.getexpectreturn)}", $"@{nameof(Return)}", $"@{nameof(Mode)}")]
    public string? FuncReturn { get; set;}
     
    /// <summary>
    /// The call function
    /// </summary>
    [Meta<SchemaType>("T")]
    [Relation<Visible, Call>(nameof(Func), $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.notempty)}", $"@{nameof(Mode)}")]
    [Relation<Valid, Assign>(nameof(Func), NS_SYSTEM_SCHEMA_REFLECT_FUNC_WITH_RETURN, $"@{nameof(Func)}", $"@{nameof(FuncReturn)}")]
    public string Func { get; set; } = string.Empty;

    /// <summary>
    /// The argument list
    /// </summary>
    [Relation<Visible, Call>(nameof(Args), $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.notempty)}", $"@{nameof(Func)}")]
    [Meta<DataNodeType>(typeof(FuncCallArgsNode))]
    public CallArg[] Args { get; set; } = [];
}

/// <summary>
/// The function call arguments
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_FUNC}.{nameof(CallArg)}")]
[Meta<DataNodeType>(typeof(FuncCallArgNode))]
[Relation<AccessEntryConsumer, Assign>(nameof(Source), $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Function.Reflect.Type.isassignableto)}", NODE_SELF, false, $"@{nameof(Type)}")]
public class CallArg: IEquatable<CallArg>
{
    /// <summary>
    /// The argument type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    [Meta<ReadOnly>(true)]
    [Meta<InVisible>(true)]
    public string? Type { get; set; }
    
    /// <summary>
    /// The argument data source, like field access path
    /// </summary>
    [Relation<InVisible, Call>(NODE_SELF, $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.notempty)}", $"@{nameof(Value)}")]
    public string? Source { get; set; }
    
    /// <summary>
    /// The source type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    [Meta<DisplayOnly>(true)]
    [Meta<InVisible>(true)]
    [Meta<AccessValueTypeResolver>(nameof(Source))]
    public string? SourceType { get; set; }
    
    /// <summary>j
    /// The const value, no complex struct value
    /// </summary>
    [Meta<SchemaType>(typeof(Object))]
    [Relation<Require, Assign>(NODE_SELF, false)]
    [Relation<OverrideType, Call>(NODE_SELF, $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $@"{nameof(Type)}")]
    [Relation<InVisible, Call>(NODE_SELF, $"{NS_SYSTEM_LOGIC}.{nameof(SystemLogic.notempty)}", $"@{nameof(Source)}")]
    [Relation<Visible, Call>(NODE_SELF, NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, "@type", true, NODE_KIND_INT, NODE_KIND_STRING, NODE_KIND_DATE, NODE_KIND_BOOL, NODE_KIND_ENUM)]
    public JsonNode? Value { get; set; }
    
    /// <summary>
    /// The node type of the call argument
    /// </summary>
    [SchemaIgnore] 
    [JsonIgnore] 
    public IValueTypeAccess? ValueType { get; set; }

    public bool Equals(CallArg? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.IsNullOrWhiteSpace(Source)
            ? string.IsNullOrWhiteSpace(other.Source) && !Value.IsEmpty() && !other.Value.IsEmpty() && Value!.ToJsonString().Equals(other.Value!.ToJsonString())
            : !string.IsNullOrWhiteSpace(other.Source) && Source.Equals(other.Source, StringComparison.OrdinalIgnoreCase);
    }
}