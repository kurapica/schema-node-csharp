using System.Collections.Concurrent;
using System.Reflection;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Function;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Struct;
using SchemaNode.Utility;
using static SchemaNode.Utility.Constant;
using GenericParameter = SchemaNode.Property.Core.GenericParameter;
using SchemaType = SchemaNode.Property.Core.SchemaType;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.Service;

/// <summary>
/// Generates FunctionSchema for each public static method found in a static class
/// annotated with [Meta&lt;SchemaType&gt;]. The class maps to a namespace; each method
/// becomes a separate function schema whose full name is either the method's own
/// [Meta&lt;SchemaType&gt;] value or "&lt;classNamespace&gt;.&lt;methodName&gt;".
/// </summary>
internal sealed class FunctionGenerator : INodeSchemaGenerator
{
    /// <summary>
    /// The system func infos
    /// </summary>
    static readonly ConcurrentDictionary<string, SchemaFuncInfo> SystemFuncInfos = new(StringComparer.OrdinalIgnoreCase);
    
    /// <summary>
    /// Gets the system func info
    /// </summary>
    public static SchemaFuncInfo? GetSystemFuncInfo(string name) => SystemFuncInfos.GetValueOrDefault(name);

    /// <inheritdoc />
    public IEnumerable<NodeSchema> GenerateSchema(SchemaRuntime runtime, Type type, string @namespace, string name, Func<Type, string, Type[]?, string?>? typeResolver = null)
    {
        // Only process static classes with namespace type related
        if (!type.IsAbstract || !type.IsSealed || type.GetMetaProperty<SchemaType>() is not {} schemaType) yield break;
        
        // Save the namespace
        NodeSchema nsSchema = NodeSchema.Create(runtime, NODE_KIND_NAMESPACE,  schemaType.Value ?? $"{@namespace}.{name}".Trim('.'), type);
        yield return nsSchema;

        foreach (MethodInfo method in type
                     .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Where(m => m is { IsSpecialName: false, IsAbstract: false, IsConstructor: false }))
        {
            if (method.GetCustomAttribute<SchemaIgnoreAttribute>()  != null) continue;
            
            // Determine schema name: explicit [Meta<ValueType>] wins, otherwise "<classNs>.<methodName>"
            schemaType = method.GetMetaProperty<SchemaType>();

            yield return BuildFunctionSchema(runtime, 
                method,
                schemaType?.Value?.GetNamespace() ?? nsSchema.FullName,
                schemaType?.Value?.GetSchemaName() ?? method.Name.ToLowerInvariant(),
                typeResolver);
        }
    }
    
    private static NodeSchema BuildFunctionSchema(SchemaRuntime runtime, MethodInfo method, string @namespace, string name, Func<Type, string, Type[]?, string?>? typeResolver = null)
    {
        // node schema
        NodeSchema schema = NodeSchema.Create(runtime, NODE_KIND_FUNCTION, @namespace, name, null, method.GetSummaryFromXmlDoc());
        if (typeResolver == null) return schema;
        
        // function info
        FunctionFlags sign = FunctionFlags.Immutable; // The system method won't be changed and already compiled
        if (method.IsGenericMethodDefinition) sign |= FunctionFlags.Generic;
        
        // Generate the arguments and result type
        ParameterInfo[] parameters = method.GetParameters();
        Type[] genericArgs = method.GetGenericArguments();
        TypeDetail[] genInfos = genericArgs.Select(g => g.GetTypeDetail()).ToArray();
        GenericParameter[]? genericDeclare = method.GetMetaProperty<Generics>()?.Value;

        // The schema context must be the first if used
        if (parameters.Length > 0 && parameters[0].ParameterType.IsAssignableTo(typeof(ISchemaContext)))
        {
            sign |= FunctionFlags.Context;
            parameters = parameters.Skip(1).ToArray();
        }
        
        // function schema
        FunctionSchema funcSchema = new ()
        {
            Return = string.Empty,
            Args = new FuncArg[parameters.Length],
            Exps = [],
        };
        foreach (IProperty prop in method.GetMetaPropertiesForSchema<IProperty>(runtime, SCHEMA_KIND_NODE_FUNCTION))
            funcSchema.SetProperty(prop);

        // Generics
        if (genericArgs.Length > 0 && genericDeclare is null)
        {
            genericDeclare = genInfos.Select(g => new GenericParameter(
                    typeResolver(g.CoreType, @namespace, genericArgs)!,
                    g.Number ? (g.OnlyFloat ? [NS_SYSTEM_NUMBER] : [NS_SYSTEM_NUMBER, NS_SYSTEM_INT]) : null
                )
            ).ToArray();
            funcSchema.SetProperty<Generics, GenericParameter[]>(genericDeclare);
        }

        // Parameter types
        List<RelationSchema> relations = [];
        TypeDetail[] paramInfos = parameters.Select(p => p.ParameterType.GetTypeDetail(true)).ToArray();
        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo p = parameters[i];
            TypeDetail pt = paramInfos[i];
            Default? defaultProp = p.GetMetaProperty<Default>();
            
            FuncArg arg = new ()
            {
                Name = p.Name ?? $"arg{i}"
            };
            
            // Require
            if (pt.Nullable || p.IsNullable() || defaultProp != null || p.IsDefined(typeof(ParamArrayAttribute), false))
            {
                pt.Kind |= TypeDetail.ParameterTypeKind.Nullable;
            }
            else
            {
                arg.SetProperty<Require, bool>(true);
            }

            // Display
            string key = ($"{schema.FullName}.{arg.Name}").ToLowerInvariant();
            arg.SetProperty<Display, LocaleString>(method.GetSummaryFromXmlDoc(p) ?? (Locale.Exist(key) ? key :  arg.Name));

            // Description from Locale File
            key = ($"{schema.FullName}.{arg.Name}.{nameof(Description).ToLowerInvariant()}").ToLowerInvariant();
            if (Locale.Exist(key))
                arg.SetProperty<Description, LocaleString>(key);

            // Default
            if (defaultProp?.Value != null)
                arg.SetProperty<Default, object>(defaultProp.Value);
                    
            // Extension Properties
            foreach (IProperty property in p.GetMetaPropertiesForSchema<IProperty>(runtime, SCHEMA_KIND_NODE_FUNC_ARG))
                arg.SetProperty(property);
            
            funcSchema.Args[i] = arg;

            // Params
            bool isVariadic = p.IsDefined(typeof(ParamArrayAttribute), false);
            if (isVariadic)
            {
                arg.SetProperty<Variadic, bool>(true);
                pt.Kind |= TypeDetail.ParameterTypeKind.Params;
            }

            // Check dynamic type
            arg.Type =  p.GetMetaProperty<SchemaType>()?.GetValue<string>() 
                        ?? typeResolver(isVariadic ? pt.CoreType : pt.Type, @namespace, genericArgs)
                        ?? throw new Exception($"Can't resolve parameter type for method {method.Name} in {@namespace}");
           
           if (!(genericDeclare is { Length: > 0 } &&
                  genericDeclare.Any(g => g.Name.Equals(arg.Type, StringComparison.OrdinalIgnoreCase))))
            {
                NodeSchema? fieldTypeSchema =
                    !string.IsNullOrWhiteSpace(arg.Type) ? runtime.GetSystemSchema(arg.Type) : null;
                if (fieldTypeSchema == null)
                    throw new Exception($"Failed to resolve type for argument {arg.Name} of function {schema.FullName}");

                if (pt.AnyArray && !fieldTypeSchema.Kind.Equals(NODE_KIND_ARRAY))
                    arg.Type = runtime.GetSystemArraySchema(arg.Type) ??
                                 throw new Exception($"Failed to resolve array schema for argument {arg.Name} of function {schema.FullName}");

                // Extension Properties
                foreach (IProperty property in p.GetMetaPropertiesForSchema<IProperty>(runtime, runtime.GetSchemaKindByNodeKind(fieldTypeSchema.Kind)))
                    arg.SetProperty(property);

                if (fieldTypeSchema.Kind.Equals(NODE_KIND_ARRAY))
                {
                    ArraySchema arraySchema = fieldTypeSchema.GetProperty<ArrayProperty>()?.Value
                                              ?? throw new Exception($"Failed to get array schema for argument {arg.Name} of function {schema.FullName}");

                    string eleName = arraySchema.Element;
                    if (arraySchema.GetProperty<Generics>()?.Value is { } generics &&
                        generics.Any(g => g.Name.Equals(eleName, StringComparison.OrdinalIgnoreCase)))
                        eleName = runtime.GetSystemSchemaGenericArguments(fieldTypeSchema.FullName).FirstOrDefault() ??
                                  eleName;

                    NodeSchema? element = runtime.GetSystemSchema(eleName);
                    if (element != null)
                        foreach (IProperty property in p.GetMetaPropertiesForSchema<IProperty>(runtime, runtime.GetSchemaKindByNodeKind(element.Kind)))
                            arg.SetProperty(property);
                }
            }
            
            
            // Argument Level Relations
            foreach (IRelationAttribute relation in p.GetCustomAttributes(inherit: false).OfType<IRelationAttribute>())
                relations.Add(relation.GetRelationSchema(arg.Name));
        }

        // Function level relations
        foreach (var relation in method.GetCustomAttributes(inherit:false).OfType<IRelationAttribute>())
            relations.Add((relation.GetRelationSchema(NODE_SELF)));
        
        // Set relations
        if (relations.Count > 0)
            funcSchema.SetProperty<Relations, RelationSchema[]>(relations.ToArray());
        
        // Return type
        TypeDetail retInfo = method.ReturnType.GetTypeDetail(true);
        if (retInfo.Task) sign |= FunctionFlags.Async;
        if (retInfo.Nullable || new NullabilityInfoContext().Create(method.ReturnParameter).ReadState == NullabilityState.Nullable) 
            sign |= FunctionFlags.NullableRet;
        
        funcSchema.Return = typeResolver(method.ReturnType, @namespace, genericArgs)
            ?? throw new Exception($"Can't resolve parameter type for method {method.Name} in {@namespace}");

        // Save the method info to cache
        SystemFuncInfos.TryAdd(schema.FullName, new SchemaFuncInfo
        {
            Name = schema.FullName,
            Method = method,
            Sign = sign,
            Generics = genInfos,
            Args = paramInfos,
            Return = retInfo
        });

        schema.SetProperty<FunctionProperty, FunctionSchema>(funcSchema);
        return schema;
    }
}

/// <summary>
/// The system schema func info
/// </summary>
internal sealed class SchemaFuncInfo
{
    /// <summary>
    /// The method name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The method info
    /// </summary>
    public MethodInfo? Method { get; internal set; }

    /// <summary>
    /// The dynamic method generated by expression
    /// </summary>
    public Delegate? DynamicMethod { get; internal set; }

    /// <summary>
    ///  The sign of the function
    /// </summary>
    public FunctionFlags Sign { get; internal set; } = FunctionFlags.None;

    /// <summary>
    /// The generic info
    /// </summary>
    public TypeDetail[] Generics { get; init; } = [];
    
    /// <summary>
    /// The argument info
    /// </summary>
    public TypeDetail[] Args { get; init; } = [];
    
    /// <summary>
    /// The return info
    /// </summary>
    public required TypeDetail Return { get; init; }

    /// <summary>
    /// The generic instances
    /// </summary>
    public ConcurrentDictionary<string, MethodInfo> GenericMethods { get; } = new();
}

