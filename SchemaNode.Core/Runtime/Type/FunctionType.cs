using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Schema;
using SchemaNode.Utility;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using SchemaNode.Node;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Service;
using JsonNode = System.Text.Json.Nodes.JsonNode;
using SchemaNode.Property.Function;
using SchemaNode.Schema.Provider;
using SchemaNode.Struct;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Runtime;

/// <summary>
/// The in-memory function schema representation
/// </summary>
public sealed class FunctionType : NodeType, IValueTypeAccess, IRelationProvider
{
    #region Properties

    /// <summary>
    /// The return type node
    /// </summary>
    public ValueType Return { get; private set; } = null!;

    /// <summary>
    /// The function arguments
    /// </summary>
    public FunctionNodeArgument[] Args { get; private set; } = [];

    /// <summary>
    /// The function expressions
    /// </summary>
    public FunctionNodeExpression[] Exps { get; private set; } = [];

    /// <summary>
    /// As type converter
    /// </summary>
    internal bool? Converter { get; private set; }

    /// <summary>
    /// The method info of the function if it's a system function
    /// </summary>
    internal MethodInfo? MethodInfo => FuncInfo?.Method;
    
    /// <summary>
    /// Whether the function is remote call only
    /// </summary>
    internal bool IsRemoteCall => Exps.Length == 0 && !IsSystemCall;

    /// <summary>
    /// Whether the function is defined as system, direct call
    /// </summary>
    internal bool IsSystemCall => (LoadState & SchemaLoadState.System) > 0;

    /// <summary>
    /// The function info
    /// </summary>
    internal SchemaFuncInfo? FuncInfo { get; private set; }
    
    /// <summary>
    /// The relations between the fields
    /// </summary>
    private List<RelationType>? _relations;

    /// <summary>
    /// The system value type
    /// </summary>
    private IValueTypeAccess? _systemObjectType;
    
    #endregion
    
    #region Methods

    /// <summary>
    /// Whether the function has the specific flags, like NoCache and etc
    /// </summary>
    public bool? HasFlag<T>() where T : Property<bool>
    {
        var prop = GetProperty<T>();
        if (prop != null) return prop.Value;

        foreach (FunctionNodeExpression exp in Exps)
            if (exp.FuncNode?.HasFlag<T>() is { } flags)
                return flags;

        return null;
    }

    #endregion

    #region Implementation

    /// <inheritdoc />
    public override async Task LoadAsync(SchemaContext context, CancellationToken token = default)
    {
        FunctionSchema? func = GetProperty<FunctionProperty>()?.Value;

        // Status
        if (func == null)
        {
            Error = ErrorCodes.NO_DEFINITION;
            return;
        }

        // for relation
        _systemObjectType = context.System.Object;

        // Return type
        ValueType? retType = !string.IsNullOrWhiteSpace(func.Return)
            ? await context.GetNodeTypeAsync<ValueType>(func.Return, Generics, GenericParams, token: token).ConfigureAwait(false)
            : null;
        if (retType == null || retType is GenericType && !IsSystemCall)
        {
            Error = ErrorCodes.FUNC_WRONG_RETURN;
            return;
        }
        Return = retType;

        // Data
        Args = func.Args?.Select(a => (FunctionNodeArgument)a).ToArray() ?? [];
        Exps = func.Exps.Select(e => (FunctionNodeExpression)e).ToArray();

        Converter = func.GetProperty<Converter>()?.Value;
        FuncInfo = FunctionGenerator.GetSystemFuncInfo(GenericParams is { Count: > 0 } ? Name.Split('<', 2, StringSplitOptions.RemoveEmptyEntries).First() : Name);

        // Argument types
        HashSet<string> existNames = [];
        for (int i = 0; i < Args.Length; i++)
        {
            var arg = Args[i];
            if (string.IsNullOrWhiteSpace(arg.Name))
            {
                Error ??= ErrorCodes.FUNC_ARG_NO_NAME;
                return;
            }
            else if (!existNames.Add(arg.Name))
            {
                Error ??= ErrorCodes.FUNC_ARG_DUPLICATE_NAME;
                return;
            }

            arg.ValueType = !string.IsNullOrWhiteSpace(arg.Type) ? await context.GetNodeTypeAsync<ValueType>(arg.Type, Generics, GenericParams, token: token).ConfigureAwait(false) : null;
            if (arg.ValueType == null || arg.ValueType is GenericType && !IsSystemCall)
            {
                Error ??= ErrorCodes.FUNC_ARG_WRONG_TYPE;
                return;
            }

            if (arg.Variadic == true && i != Args.Length - 1)
            {
                Error ??= ErrorCodes.FUNC_ARG_VARIADIC_MUST_BE_LAST;
                return;
            }
        }

        // Load Relation
        if (!IsGenericDefinition && func.GetProperty<Relations>()?.Value is { Length: > 0 } relations)
        {
            foreach (RelationSchema relation in relations)
            {
                // Gets the target type
                IValueTypeAccess? currentType = GetAccessValueType(relation.Target);
                if (currentType == null) continue;

                // Gets the property type
                var kind = (context.Runtime as SchemaRuntime)?.GetSchemaKindByNodeKind(currentType.Kind);
                PropertyType? prop = await context.GetPropertyType(relation.Property, token, kind, SCHEMA_KIND_NODE_FUNC_ARG).ConfigureAwait(false);
                if (prop == null) continue;

                // Only work for constraint properties
                Type? propType = prop.GetCsharpType();
                if (propType == null) continue;

                var relationType = await relation.LoadAsync(context, this, [kind, SCHEMA_KIND_NODE_FUNC_ARG], token).ConfigureAwait(false);
                Error ??= relationType.Error;

                _relations ??= [];
                _relations.Add(relationType);
            }
        }
    }
    
    /// <inheritdoc />
    public override void Unload()
    {
        Args = [];
        Exps = [];
        _relations = null;

        // Clear function info to be re-compiled
        ClearFunctionInfo();
    }

    /// <inheritdoc />
    public override IEnumerable<NodeType> GetReferenceTypes()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Return == null) yield break;
        
        if (Return is not GenericType)
            yield return Return;

        foreach (FunctionNodeArgument arg in Args)
        {
            if (arg.ValueType != null && arg.ValueType is not GenericType)
                yield return arg.ValueType;
        }

        foreach (FunctionNodeExpression exp in Exps)
        {
            if (exp.ValueType != null && exp.ValueType is not GenericType)
                yield return exp.ValueType;

            if (exp.FuncNode != null)
                yield return exp.FuncNode;

            if (exp.Args is { Length: > 0 })
            {
                foreach (var callArg in exp.Args)
                    if (callArg.ValueType != null && callArg.ValueType is not GenericType && callArg.ValueType is ValueType v)
                        yield return v;
            }
        }
        
        if (_relations != null)
            foreach(var r in _relations.OfType<INodeReferences>())
                foreach(var node in r.GetReferenceTypes())
                    yield return node;

        foreach (var type in base.GetReferenceTypes())
            yield return type;
    }

    /// <summary>
    /// Gets the property with the given type
    /// </summary>
    public override T? GetProperty<T>() where T : class 
        => base.GetProperty<T>() ?? Runtime?.GetSchemaKindProperty<T>(SchemaKind);

    /// <summary>
    /// Gets the properties with the given type
    /// </summary>
    public override IEnumerable<T> GetProperties<T>()
        => this.JoinProperties(base.GetProperties<T>(), Runtime?.GetSchemaKindProperties<T>(SchemaKind));

    /// <summary>
    /// Gets relations
    /// </summary>
    public IEnumerable<RelationType> GetRelations() => _relations?.AsEnumerable() ?? [];
    
    /// <inheritdoc/>
    public IValueTypeAccess? GetAccessValueType(string path)
    {
        string[] access = path.Split('.', 2, StringSplitOptions.TrimEntries);
        if (access[0].Equals(FUNC_RETURN, StringComparison.OrdinalIgnoreCase)) return Return;
        var a = Args.FirstOrDefault(a => a.Name.Equals(access[0], StringComparison.OrdinalIgnoreCase));
        if (a != null)
            return a.ValueType;
        return _systemObjectType; // only used to pass the relation checks
    }

    /// <inheritdoc/>
    public IEnumerable<Entry<string>> GetAccessEntries()
    {
        yield return new Entry<string>
        {
            Value = FUNC_RETURN,
            HasChildren = Return.HasAccessEntries
        };
        foreach (FunctionNodeArgument a in Args)
        {
            var entry = new Entry<string>
            {
                Value = a.Name,
                HasChildren = false
            };
            var display = a.GetProperty<Display>();
            if (display != null) entry.SetProperty(display);
            yield return entry;
        }
    }

    /// <inheritdoc/>
    public bool IsAssignableTo(IValueTypeAccess other)
    {
        return false;
    }

    /// <inheritdoc/>
    public bool HasAccessEntries => true;
    
    /// <inheritdoc/>
    public IValueAccess Create(ISchemaContext? context, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders)
    {
        throw new NotImplementedException();
    }

    /// <inheritdoc/>
    public override Type? GetCsharpType(bool nullable = false)
    {
        return null;
    }

    /// <inheritdoc/>
    public Task<IValueAccess?> ValidateValueAsync(ISchemaContext context, object? value, CancellationToken token = default)
    {
        return Task.FromResult<IValueAccess?>(null);
    }
    
    #endregion

    #region Cache Management
    
    /// <summary>
    /// Sets the runtime function cache
    /// </summary>
    public TV? SetRuntimeFuncCache<TV>(Type TK, TV? value)
    {
        if (value == null)
        {
            if (_runtimeFuncCache.TryGetValue(TK, out ConcurrentDictionary<Type, object>? dict))
                dict.TryRemove(typeof(TV), out _);
        }
        else
        {
            _runtimeFuncCache.GetOrAdd(TK, _ => new ConcurrentDictionary<Type, object>())
                .AddOrUpdate(typeof(TV), value, (_, _) => value);
        }
        return value;
    }
    
    /// <summary>
    /// Sets the runtime function cache
    /// </summary>
    public TV? SetRuntimeFuncCache<TK, TV>(TV? value) => SetRuntimeFuncCache(typeof(TK), value);

    /// <summary>
    /// Try to get the runtime function cache
    /// </summary>
    public bool TryGetRuntimeFuncCache<TV>(Type TK, out TV? value)
    {
        if (_runtimeFuncCache.TryGetValue(TK, out ConcurrentDictionary<Type, object>? dict) &&
            dict.TryGetValue(typeof(TV), out object? obj) &&
            obj is TV v)
        {
            value = v;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Try to get the runtime function cache
    /// </summary>
    public bool TryGetRuntimeFuncCache<TK, TV>(out TV? value)
    {
        if (TryGetRuntimeFuncCache(typeof(TK), out TV? obj))
        {
            value = obj;
            return true;
        }
        value = default;
        return false;
    }
    
    /// <summary>
    /// Clear the runtime function cache for the type
    /// </summary>
    public void ClearRuntimeFuncCache(Type TK)
    {
        _runtimeFuncCache.TryRemove(TK, out _);
    }
    
    /// <summary>
    /// Clear the runtime function cache for the type
    /// </summary>
    public void ClearRuntimeFuncCache<TK>()
    {
        _runtimeFuncCache.TryRemove(typeof(TK), out _);
    }

    #endregion

    #region Compilation
    
    /// <summary>
    /// Pre-compile the function expression trees
    /// </summary>
    public async Task<FunctionTypeSchema?> PreCompileAsync(SchemaContext context)
    {
        try
        {
            Error = null;
            return await context.VisitFunctionTypeAsync(this).ConfigureAwait(false);
        }
        catch(FunctionVisitException fex)
        {
            Error ??= fex.Status;
        }
        catch(Exception ex)
        {
            context.LogError(ex, "FunctionType LoadAsync Error: {0}", Name);
            Error ??= ErrorCodes.FUNC_COMPILE_ERROR;
        }

        return null;
    }
    
    // Clear the function info to be re-complied
    private void ClearFunctionInfo()
    {
        if (FuncInfo != null && (FuncInfo.Sign & FunctionFlags.Immutable) > 0) return; // Immutable, no need to clear

        _runtimeFuncCache.Clear();
        FuncInfo = null;
        foreach (FunctionType f in GetUsedBy().OfType<FunctionType>())
            f.ClearFunctionInfo();
    }

    /// <summary>
    /// Gets the function info
    /// </summary>
    internal async Task<SchemaFuncInfo?> GetSchemaFuncInfoAsync(SchemaContext context)
    {
        if (FuncInfo != null) return FuncInfo.Method != null ? FuncInfo : null;
        
        // Only full-filled function can be complied
        if (Error != null) throw new Exception($"The {Name} can't be compiled because of {Error}");

        // Build Exp
        SchemaFuncInfo funcInfo = new ()
        {
            Name = Name,
            Sign = FunctionFlags.Context, // always use context for dynamic func
            Args = Args.Select(a =>
            {
                TypeDetail info = a.ValueType!.GetNodeTypeDetails();
                if (!a.Require) info.Kind |= TypeDetail.ParameterTypeKind.Nullable;
                return info;
            }).ToArray(),
            Return = Return.GetNodeTypeDetails()
        };

        // Remote call, no dynamic function required
        if (IsRemoteCall)
        {
            funcInfo.Sign |= FunctionFlags.Remote | FunctionFlags.Async;
            return funcInfo;
        }
        
        // Compile dynamic method
        funcInfo.DynamicMethod = await context.CompileFunctionTypeAsync(this).ConfigureAwait(false) ?? throw new Exception($"The function {Name} dynamic method compile failed");
        funcInfo.Method = funcInfo.DynamicMethod.Method;
        
        // Compile
        FuncInfo = funcInfo;
        return FuncInfo;
    }

    #endregion

    #region Call Function
    
    /// <summary>
    /// Call the system function asynchronously
    /// </summary>
    private async Task<object?> CallSystemFuncAsync(SchemaContext context, object?[] args, string? rType = null, CancellationToken token = default)
    {
        // Cache
        bool enableCache = this.GetProperty<ServerOnly>()?.Value == true && this.GetProperty<NoCache>()?.Value != true && args.All(a => a is null || Type.GetTypeCode(a.GetType()) != TypeCode.Object);
        var cache = enableCache ? context.GetOrAddContextItem<Dictionary<string, object>>() : null;
        string? key = enableCache ? string.Join('|', args.Select(a => a is null ? "<NULL>" : a.ToString())) : null;
        if (cache != null && cache.TryGetValue(key!, out object? v))
            return v is DBNull ? null : v;

        // Argument validation
        SchemaFuncInfo funcInfo = await GetSchemaFuncInfoAsync(context).ConfigureAwait(false) ?? throw new Exception($"Function {Name} can't be complied");
        
        // Generic types
        Type?[] generics = new Type?[funcInfo.Generics.Length];
        Type? GetArgType(TypeDetail arg, Type? maybeType = null)
        {
            if (arg.IsGenericParameter)
            {
                int idx = Array.FindIndex(funcInfo.Generics, f => f.CoreType == arg.CoreType);
                if (idx < 0) return maybeType;
                if (arg.AnyArray && maybeType != null)
                {
                    generics[idx] ??= maybeType.GetTypeDetail().CoreType;
                    return maybeType;
                }
                generics[idx] ??= maybeType;
                if (generics[idx] is null) return maybeType;
                if (arg.Params) return generics[idx];
                if (arg.List) return typeof(List<>).MakeGenericType(generics[idx]!);
                if (arg.Array) return generics[idx]!.MakeArrayType();
                if (arg.Enumerable) return typeof(IEnumerable<>).MakeGenericType(generics[idx]!);
                return generics[idx];
            }
            else if (arg.IsGenericType && arg.GenericArguments?.Any(g => g.IsGenericParameter) == true)
            {
                Type[] genArgs = new Type[arg.GenericArguments!.Length];
                if (maybeType != null && maybeType.GetGenericTypeDefinition() != arg.GenericDefine?.CoreType)
                    throw new Exception($"The generic type {maybeType.Name} is not match the definition {arg.GenericDefine?.CoreType.Name} for argument {arg.CoreType}");
                
                Type[]? maybeGenArgs = maybeType?.GetGenericArguments();
                for (int i = 0; i < arg.GenericArguments.Length; i++)
                    genArgs[i] = GetArgType(arg.GenericArguments[i], maybeGenArgs?.ElementAtOrDefault(i)) ?? throw new Exception($"Can't solve the generic type for argument {arg.CoreType}");
                return arg.GenericDefine?.CoreType.MakeGenericType(genArgs);
            }
            return arg.Type;
        }
        
        // parse return type
        if (!string.IsNullOrWhiteSpace(rType) && funcInfo.Return.IsGenericParameter)
        {
            Type? rCsharpType = (await context.GetNodeTypeAsync(rType, token: token).ConfigureAwait(false))?.GetCsharpType();
            if (rCsharpType != null) GetArgType(funcInfo.Return, rCsharpType);
        }
        
        // parse parameters
        object?[] callArgs = new object[funcInfo.Args.Length];
        for (int i = 0; i < funcInfo.Args.Length; i++)
        {
            TypeDetail arg = funcInfo.Args[i];
            FunctionNodeArgument argInfo = Args[i];

            // non params
            if (!arg.Params)
            {
                object? argObj = args.ElementAtOrDefault(i);
                JsonNode? argJson = argObj as JsonNode;
                IValueAccess? argNode = argObj as IValueAccess;

                // check null or empty
                if (argObj == null || argJson != null && argJson.IsEmpty() || argNode is { IsEmpty: true })
                {
                    if (arg.Nullable)
                    {
                        if (Args[i].Default != null)
                        {
                            argObj = Args[i].Default;
                            argNode = null;
                            argJson = null;
                        }
                        else
                            continue;
                    }
                    else
                        throw new Exception($"The {i + 1} argument must be provided");
                }

                // Parse argument
                var eleType = GetArgType(arg, argNode?.Type.GetCsharpType() ?? (argJson == null ? argObj?.GetType() : null));

                // JsonNode
                if (argJson != null)
                {
                    (object? o, Type? _, Type? gen) = arg.ParseValue(argJson, eleType);
                    callArgs[i] = o ?? throw new Exception($"The {i + 1} argument must be provided and valid");
                    if (eleType == null)
                    {
                        GetArgType(arg, gen ?? o.GetType());
                    }
                    else if (eleType.IsAssignableTo(typeof(IValueAccess)))
                    {
                        GetArgType(arg, eleType);
                        if (argInfo.ValueType != null && argInfo.ValueType is not GenericType)
                        {
                            var node = argInfo.ValueType.Create(context);
                            if (!node.TrySetValue(argJson)) throw new Exception($"The {i + 1} argument must be provided and valid");
                            callArgs[i] = node;
                        }
                        else
                            throw new Exception($"Can't solve the {i + 1} argument type");
                    }
                }
                // DataNode
                else if (argNode != null)
                {
                    if (eleType != null && eleType.IsAssignableTo(typeof(IValueAccess)))
                        callArgs[i] = argNode;
                    else
                        callArgs[i] = eleType != null && argNode.TryGetValue(eleType, out var r) ? r : throw new Exception($"The {i + 1} argument must be provided and valid");
                }
                // object
                else
                {
                    callArgs[i] = eleType != null && eleType.TryConvert(argObj, out var r) ? r : throw new Exception($"The {i + 1} argument must be provided and valid");
                }
            }

            // Params
            else
            {
                Type? eleType = GetArgType(arg);
                eleType = eleType?.GetElementType() ?? eleType;
                ValueType? schemaType = argInfo.ValueType;
                List<object?> values = [];
                int index = funcInfo.Args.Length - 1;

                // An actual argument that itself is an array is unpacked into multiple trailing arguments
                // when its elements match the variadic element type.
                foreach (object? item in VariadicArgs.Unpack(args, index, eleType))
                {
                    object? argObj = item;
                    JsonNode? argJson = argObj as JsonNode;
                    IValueAccess? argNode = argObj as IValueAccess;

                    if (argObj == null || argJson != null && argJson.IsEmpty() || argNode is { IsEmpty: true }) continue;

                    // JsonNode
                    if (argJson != null)
                    {
                        (object? o, Type? _, Type? gen) = arg.ParseValue(argJson, eleType);
                        argObj = o ?? throw new Exception($"The {index + 1} argument not valid");
                        eleType ??= GetArgType(arg, gen ?? o.GetType());

                        if (eleType != null && eleType.IsAssignableTo(typeof(IValueAccess)))
                        {
                            if (schemaType != null && schemaType is not GenericType)
                            {
                                var node = schemaType.Create(context);
                                if (!node.TrySetValue(argJson)) throw new Exception($"The {index + 1} argument not valid");
                                argObj = node;
                            }
                            else
                                throw new Exception($"Can't solve the {index + 1} argument type");
                        }
                    }
                    // AnySchemaNode
                    else if (argNode != null)
                    {
                        if (eleType != null && eleType.IsAssignableTo(typeof(IValueAccess)))
                            argObj = argNode;
                        else
                        {
                            eleType ??= GetArgType(arg, argNode.Type.GetCsharpType());
                            argObj = argNode.TryGetValue(eleType!, out var r) ? r : throw new Exception($"The {index + 1} argument not valid");
                        }
                    }
                    // object
                    else
                    {
                        eleType ??= GetArgType(arg, argObj.GetType());
                        argObj = eleType!.TryConvert(argObj, out var r) ? r : throw new Exception($"The {index + 1} argument not valid");
                    }

                    if (eleType == null) throw new Exception($"The {index + 1} argument not valid");

                    values.Add(argObj);
                    index++;
                }

                eleType ??= typeof(object);
                Array array = Array.CreateInstance(eleType, values.Count);
                for (int j = 0; j < values.Count; j++)
                    array.SetValue(values[j], j);
                callArgs[i] = array;
            }
        }
        
        if ((funcInfo.Sign & FunctionFlags.Context) > 0)
            callArgs = callArgs.Prepend(context).ToArray();
        
        // Call the method
        MethodInfo callMethod = funcInfo.Method!;

        // Gets the generic method instance
        if ((funcInfo.Sign & FunctionFlags.Generic) > 0)
        {
            for (int i = 0; i < generics.Length; i++) generics[i] ??= typeof(object);

            string genSign = string.Join('|', generics.Select(p => (Nullable.GetUnderlyingType(p!) ?? p!).FullName));
            callMethod = funcInfo.GenericMethods.GetOrAdd(genSign, _ => funcInfo.Method!.MakeGenericMethod(generics!));
        }

        // Call the method
        object? res = (funcInfo.Sign & FunctionFlags.Async) > 0
            ? GetCallAsyncFunc(callMethod.ReturnType.GetGenericArguments()[0]).Invoke(null, [callMethod, callArgs])
            : callMethod.Invoke(null, callArgs);

        // Cache
        if (cache != null)
            cache[key!] = res is null ? DBNull.Value : res;
        return res;
    }
    
    /// <summary>
    /// Call the function asynchronously
    /// </summary>
    public async Task<T?> CallAsync<T, TC>(SchemaContext context, object?[] args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        where TC: CompileContext
    {
        // A full-mode context is shared by many asynchronous flows (one per screen) and is also the
        // context the screen data nodes are bound to. Run the function on a temporary non-full
        // context so the compiled data nodes stay out of it, while keeping the request identity
        // (access and other context items) and binding the value access arguments to it.
        if (context.FullMode)
        {
            using IServiceScope scope = context.GetRequiredService<IServiceScopeFactory>().CreateScope();
            SchemaContext scoped = scope.ServiceProvider.GetRequiredService<SchemaContext>();
            scoped.Locale = context.Locale;
            scoped.CopySchemaContextItem(context);

            object?[] scopedArgs = new object?[args.Length];
            for (int i = 0; i < args.Length; i++)
                scopedArgs[i] = args[i] is DataNode node ? node.Clone(scoped) : args[i];

            T? ret = await CallAsync<T, TC>(scoped, scopedArgs, rType, mode, token).ConfigureAwait(false);

            // The scoped context is disposed when this branch returns, so a value access produced by
            // the call must not keep depending on it. The detached clone is a standalone copy.
            return ret is IValueAccess retAccess ? (T)retAccess.Clone() : ret;
        }

        object? result = null;

        // Remote call
        if (IsRemoteCall)
        {
            JsonArray cArgs = [];
            foreach (object? arg in args) 
                cArgs.Add(arg.ToJsonNode());

            // ReSharper disable once SuspiciousTypeConversion.Global
            result = Provider != null && Provider.IsAssignableTo(typeof(IFunctionSchemaProvider))
                ? await (context.GetRequiredService(Provider) as IFunctionSchemaProvider)!.CallFunctionAsync(Name, cArgs, rType, mode, token).ConfigureAwait(false)
                : null;
        }
        else
        {
            bool isCall = mode == ApplyMode.Call;
            int arrayIdx = -1;
            Type? arrayEleType = null;

            // Argument validation
            FunctionTypeSchema funcSchema = await context.VisitFunctionTypeAsync<TC>(this).ConfigureAwait(false);

            // The last declared argument may be variadic, its trailing arguments are unpacked and merged
            int variadicIdx = isCall && Args.Length > 0 && Args[^1].Variadic == true ? Args.Length - 1 : -1;
            Type? variadicEleType = null;
            ValueType? variadicSchemaType = null;
            List<object?> variadicArgs = [];
            if (variadicIdx >= 0 && funcSchema.Args.FirstOrDefault(a => a.Index == variadicIdx) is { } variadicArg)
            {
                IValueTypeAccess? eleType = variadicArg.ValueType is ArrayType variadicArray ? variadicArray.Element : variadicArg.ValueType;
                variadicSchemaType = eleType as ValueType;
                variadicEleType = eleType?.GetCsharpType();
            }
            
            // parse parameters
            int cnt = Math.Max(funcSchema.Args.Length, args.Length);
            object?[] callArgs = new object[cnt];
            for (int i = 0; i < cnt; i++)
            {
                ArgumentExp? arg = funcSchema.Args.ElementAtOrDefault(i) ?? (funcSchema.Args.Length > 0 ? funcSchema.Args.Last() : null);
                FunctionNodeArgument? funcArg = Args.ElementAtOrDefault(i) ?? (Args.Length > 0 ? Args.Last() : null);

                // validate argument
                object? argObj = args.ElementAtOrDefault(i);
                JsonNode? argJson = argObj as JsonNode;
                IValueAccess? argNode = argObj as IValueAccess;

                // A function that declares no arguments can still be invoked with values supplied by
                // the caller. Pass those through untouched instead of indexing an empty declaration
                // (Last() on the empty arrays used to throw "Sequence contains no elements").
                if (arg is null || funcArg is null)
                {
                    callArgs[i] = argObj;
                    continue;
                }

                // Variadic arguments, an array value is unpacked into the trailing arguments
                if (i >= variadicIdx && variadicIdx >= 0)
                {
                    if (argObj != null && (argJson == null || !argJson.IsEmpty()) && argNode is not { IsEmpty: true })
                    {
                        foreach (object? item in VariadicArgs.Unpack([argObj], 0, variadicEleType))
                        {
                            if (item == null || item is IValueAccess { IsEmpty: true }) continue;
                            variadicArgs.Add(ConvertVariadicArg(item));
                        }
                    }
                    continue;
                }

                // check null or empty
                if (argObj == null || (argJson != null && argJson.IsEmpty()) || argNode is { IsEmpty: true } && argNode.Type.Kind != NODE_KIND_ARRAY)
                {
                    if (!arg.Require)
                    {
                        var a = Args.ElementAtOrDefault(i) ?? Args.Last();
                        if (a.Default != null)
                        {
                            argObj = a.Default;
                            argJson = null;
                            argNode = null;
                        }
                        else
                            continue;
                    }
                    else
                        throw new Exception($"The {i + 1} argument must be provided");
                }


                // Parse argument
                var eleType = funcArg.Variadic == true && arg.ValueType is ArrayType arrType ? arrType.Element?.GetCsharpType() :  arg.ValueType.GetCsharpType();

                // The declared type may still depend on an unsolved generic parameter, for example
                // IEnumerable<T>, which is erased to IEnumerable<object> here. Converting the argument with
                // that erased type hides the real element type and pins the generic argument to object.
                // The argument node knows its concrete element type, so keep the same container shape and
                // take the element type from the node instead.
                if (argNode != null && IsGenericDependent(arg.ValueType) && eleType is { IsGenericType: true })
                {
                    Type? nodeType = argNode.Type.GetCsharpType();
                    if (nodeType is { IsGenericType: true } &&
                        nodeType.GetGenericTypeDefinition() == eleType.GetGenericTypeDefinition())
                        eleType = nodeType;
                }

                // indicate the array
                if (!isCall && arg.ValueType is not ArrayType &&
                    (argObj is JsonArray || argObj.GetType().IsArrayType()) && arrayIdx == -1)
                {
                    if (argObj is ArrayAccessNode) // lazy loading
                    {
                        callArgs[i] = argObj;
                    }
                    else
                    {
                        List<object> maps = [];

                        IEnumerable<object> values = argObj is System.Collections.IEnumerable list
                            ? list.Cast<object>()
                            : throw new Exception($"The {i + 1} argument must be provided and valid");
                        foreach (object value in values)
                        {
                            if (eleType != null)
                            {
                                if (eleType.IsAssignableTo(typeof(IValueAccess)))
                                {
                                    var node = arg.ValueType.Create(context);
                                    if (!node.TrySetValue(value))
                                        throw new Exception($"The {i + 1} argument must be provided and valid");
                                    maps.Add(node);
                                }
                                else
                                {
                                    // DataNode
                                    if (value is IValueAccess dataNode)
                                    {
                                        maps.Add(dataNode.TryGetValue(eleType, out var o)
                                            ? o!
                                            : throw new Exception($"The {i + 1} argument must be provided and valid"));
                                    }

                                    // other
                                    else
                                    {
                                        maps.Add(eleType.TryConvert(value, out var o)
                                            ? o!
                                            : throw new Exception($"The {i + 1} argument must be provided and valid"));
                                    }
                                }
                            }
                            else
                            {
                                maps.Add(value);
                            }
                        }

                        callArgs[i] = maps.ToArray();
                    }
                    arrayIdx = i;
                    arrayEleType = eleType;
                }
                else if (eleType != null)
                {
                    if (eleType.IsAssignableTo(typeof(IValueAccess)))
                    {
                        var node = arg.ValueType.Create(context);
                        if (!node.TrySetValue(argObj))
                            throw new Exception($"The {i + 1} argument must be provided and valid");
                        callArgs[i] = node;
                    }
                    else
                    {
                        // DataNode
                        if (argNode != null)
                        {
                            callArgs[i] = argNode.TryGetValue(eleType, out var o)
                                ? o
                                : throw new Exception($"The {i + 1} argument must be provided and valid");
                        }

                        // JsonNode | object
                        else
                        {
                            callArgs[i] = eleType.TryConvert(argObj, out var o)
                                ? o
                                : throw new Exception($"The {i + 1} argument must be provided and valid");
                        }
                    }
                }
                else
                {
                    callArgs[i] = argObj;
                }
            }
            
            // The variadic arguments are merged, a compiled function accepts them as one array while
            // a system function takes the trailing arguments one by one
            if (variadicIdx >= 0)
            {
                if (IsSystemCall)
                {
                    callArgs = [.. callArgs.Take(variadicIdx), .. variadicArgs];
                }
                else
                {
                    Array merged = Array.CreateInstance(variadicEleType ?? typeof(object), variadicArgs.Count);
                    for (int k = 0; k < variadicArgs.Count; k++)
                        merged.SetValue(variadicArgs[k], k);
                    callArgs = [.. callArgs.Take(variadicIdx), merged];
                }
            }
            
            // All custom function use context
            if (!IsSystemCall)
            {
                callArgs = callArgs.Prepend(context).ToArray();
                if (arrayIdx >= 0)
                    arrayIdx++;
            }

            // Converts the trailing argument value to the element type of the variadic argument
            object? ConvertVariadicArg(object? item)
            {
                if (variadicEleType == null) return item;

                // Schema node element
                if (variadicEleType.IsAssignableTo(typeof(IValueAccess)))
                {
                    if (item is IValueAccess) return item;
                    if (variadicSchemaType?.Create(context) is { } node && node.TrySetValue(item)) return node;
                    throw new Exception($"The {variadicIdx + 1} argument must be provided and valid");
                }

                // Node value
                if (item is IValueAccess dataNode)
                {
                    return dataNode.TryGetValue(variadicEleType, out object? nodeValue)
                        ? nodeValue
                        : throw new Exception($"The {variadicIdx + 1} argument must be provided and valid");
                }

                return variadicEleType.TryConvert(item, out object? value)
                    ? value
                    : throw new Exception($"The {variadicIdx + 1} argument must be provided and valid");
            }

            // Lazy array access yields nodes; custom compiled methods expect the declared value type
            object? ConvertLazyArg(IValueAccess? value)
            {
                if (value is null || IsSystemCall || arrayEleType is null || arrayEleType.IsAssignableTo(typeof(IValueAccess)))
                    return value;
                return value.TryGetValue(arrayEleType, out var v)
                    ? v
                    : throw new Exception($"The {arrayIdx + 1} argument must be provided and valid");
            }

            Delegate? method = !IsSystemCall 
                ? await context.CompileFunctionTypeAsync<TC>(this).ConfigureAwait(false) ?? throw new Exception($"The function {Name} dynamic method compile failed") 
                : null;

            // Call
            try
            {
                if (!isCall)
                {
                    var returnType = !string.IsNullOrWhiteSpace(rType) ? await context.GetNodeTypeAsync<ValueType>(rType, token: token).ConfigureAwait(false) : null;
                    switch (mode)
                    {
                        case ApplyMode.Map:
                            rType = (returnType as ArrayType)?.Element?.Name;
                            break;
                        case ApplyMode.First:
                        case ApplyMode.Last:
                        case ApplyMode.Filter:
                        case ApplyMode.Count:
                        case ApplyMode.All:
                        case ApplyMode.Any:
                            rType = context.System.Bool.Name;
                            break;
                    }
                }
                
                if (mode == ApplyMode.Call)
                {
                    result = await getResult().ConfigureAwait(false);
                }
                else if (arrayIdx >= 0)
                {
                    switch (mode)
                    {
                        case ApplyMode.Map:
                        {
                            List<object> results = [];
                            bool isLazy = callArgs[arrayIdx] is ArrayAccessNode;
                            IEnumerable<object> col = isLazy ? (ArrayAccessNode)callArgs[arrayIdx]! : (callArgs[arrayIdx] as object[])!;
                            foreach (var t in col)
                            {
                                callArgs[arrayIdx] = isLazy ? ConvertLazyArg(t as IValueAccess) : t;
                                object? m = await getResult().ConfigureAwait(false);
                                if (m != null) results.Add(m);
                            }

                            if (results.Count > 0)
                            {
                                if (results[0] is IValueAccess n)
                                {
                                    var arrayNode = ((await context.GetArrayNodeTypeAsync(n.Type, token).ConfigureAwait(false))!.Create(context) as ArrayNode)!;
                                    arrayNode.AddRange(results);
                                    result = arrayNode;
                                }
                                else if (results[0] is JsonNode)
                                {
                                    var jsonArray = new JsonArray();
                                    foreach (object obj in results)
                                        jsonArray.Add(obj);
                                    result = jsonArray;
                                }
                                else
                                    result = results.ToArray();
                            }

                            break;
                        }
                        case ApplyMode.Filter:
                        {
                            List<object> results = [];
                            if (callArgs[arrayIdx] is ArrayAccessNode accessNode)
                            {
                                foreach (var t in accessNode.ArrayNode)
                                {
                                    callArgs[arrayIdx] = ConvertLazyArg(t.GetAccessValue(accessNode.ArrayAccess));
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                        results.Add(t);
                                }
                            }
                            else
                            {
                                foreach (var t in (callArgs[arrayIdx] as object[])!)
                                {
                                    callArgs[arrayIdx] = t;
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                        results.Add(t);
                                }
                            }

                            if (results.Count > 0)
                            {
                                if (results[0] is IValueAccess n)
                                {
                                    var arrayNode =
                                        ((await context.GetArrayNodeTypeAsync(n.Type, token).ConfigureAwait(false))!.Create(context) as ArrayNode)!;
                                    arrayNode.AddRange(results);
                                    result = arrayNode;
                                }
                                else if (results[0] is JsonNode)
                                {
                                    var jsonArray = new JsonArray();
                                    foreach (object obj in results)
                                        jsonArray.Add(obj);
                                    result = jsonArray;
                                }
                                else
                                    result = results.ToArray();
                            }
                            
                            break;
                        }
                        case ApplyMode.Reduce:
                        {
                            bool isLazy = callArgs[arrayIdx] is ArrayAccessNode;
                            object[] col = isLazy ? ((ArrayAccessNode)callArgs[arrayIdx]!).ToArray() : (callArgs[arrayIdx] as object[])!;
                            int firstArg = IsSystemCall ? 0 : 1; // custom calls receive the context first
                            int reduceIdx = arrayIdx == firstArg ? arrayIdx + 1 : arrayIdx - 1;
                            object? reduce = callArgs[reduceIdx];
                            int startIndex = 0;
                            while (reduce is null)
                                reduce = isLazy ? ConvertLazyArg(col.ElementAtOrDefault(startIndex++) as IValueAccess) : col.ElementAtOrDefault(startIndex++);

                            for (int i = startIndex; i < col.Length; i++)
                            {
                                callArgs[arrayIdx] = isLazy ? ConvertLazyArg(col[i] as IValueAccess) : col[i];
                                object? m = await getResult().ConfigureAwait(false);
                                if (m != null) callArgs[reduceIdx] = m;
                            }

                            result = callArgs[reduceIdx];
                            break;
                        }
                        case ApplyMode.First:
                        {
                            if (callArgs[arrayIdx] is ArrayAccessNode accessNode)
                            {
                                foreach (var t in accessNode.ArrayNode)
                                {
                                    callArgs[arrayIdx] = ConvertLazyArg(t.GetAccessValue(accessNode.ArrayAccess));
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                    {
                                        result = t;
                                        break;
                                    }
                                }
                            }
                            else
                            {
                                foreach (object c in (callArgs[arrayIdx] as object[])!)
                                {
                                    callArgs[arrayIdx] = c;
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                    {
                                        result = c;
                                        break;
                                    }
                                }
                            }
                            break;
                        }
                        case ApplyMode.Last:
                        {
                            if (callArgs[arrayIdx] is ArrayAccessNode accessNode)
                            {
                                for (int i = accessNode.ArrayNode.Count - 1; i >= 0; i--)
                                {
                                    IValueAccess? item = accessNode.ArrayNode[i] as IValueAccess;
                                    callArgs[arrayIdx] = ConvertLazyArg(item?.GetAccessValue(accessNode.ArrayAccess));
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                    {
                                        result = item;
                                        break;
                                    }
                                }
                            }
                            else
                            {
                                object[] col = (callArgs[arrayIdx] as object[])!;
                                for (int i = col.Length - 1; i >= 0; i--)
                                {
                                    callArgs[arrayIdx] = col[i];
                                    object? v = await getResult().ConfigureAwait(false);
                                    if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                    {
                                        result = col[i];
                                        break;
                                    }
                                }
                            }
                            break;
                        }
                        case ApplyMode.Count:
                        {
                            bool isLazy = callArgs[arrayIdx] is ArrayAccessNode;
                            IEnumerable<object> col = isLazy ? (ArrayAccessNode)callArgs[arrayIdx]! : (callArgs[arrayIdx] as object[])!;
                            int count = 0;
                            foreach(var c in col)
                            {
                                callArgs[arrayIdx] = isLazy ? ConvertLazyArg(c as IValueAccess) : c;
                                object? v = await getResult().ConfigureAwait(false);
                                if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                    count++;
                            }
                            result = count;
                            break;
                        }
                        case ApplyMode.All:
                        {
                            bool isLazy = callArgs[arrayIdx] is ArrayAccessNode;
                            IEnumerable<object> col = isLazy ? (ArrayAccessNode)callArgs[arrayIdx]! : (callArgs[arrayIdx] as object[])!;
                            bool all = true;
                            foreach(var c in col)
                            {
                                callArgs[arrayIdx] = isLazy ? ConvertLazyArg(c as IValueAccess) : c;
                                object? v = await getResult().ConfigureAwait(false);
                                if (!(v is bool and true || v is BoolNode bn && bn.GetValue<bool>()))
                                {
                                    all = false;
                                    break;
                                }
                            }
                            result = all;
                            break;
                        }
                        case ApplyMode.Any:
                        {
                            bool isLazy = callArgs[arrayIdx] is ArrayAccessNode;
                            IEnumerable<object> col = isLazy ? (ArrayAccessNode)callArgs[arrayIdx]! : (callArgs[arrayIdx] as object[])!;
                            bool any = false;
                            foreach(var c in col)
                            {
                                callArgs[arrayIdx] = isLazy ? ConvertLazyArg(c as IValueAccess) : c;
                                object? v = await getResult().ConfigureAwait(false);
                                if (v is bool and true || v is BoolNode bn && bn.GetValue<bool>())
                                {
                                    any = true;
                                    break;
                                }
                            }
                            result = any;
                            break;
                        }
                        default:
                            throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
                    }
                }
            }
            catch (Exception ex)
            {
                while (ex.InnerException != null) ex = ex.InnerException;
                // ReSharper disable once PossibleIntendedRethrow
                throw ex;
            }

            async Task<object?> getResult()
            {
                if (IsSystemCall) return await CallSystemFuncAsync(context, callArgs, rType, token).ConfigureAwait(false);
                return method!.DynamicInvoke(callArgs);
            }
        }

        // Parse the return type
        if (result == null) return default(T);
        if (result is T r) return r;
        if (typeof(T).IsAssignableTo(typeof(IValueAccess)))
        {
            return await context.GetSchemaNodeAsync(result, token: token).ConfigureAwait(false) is T rNode ? rNode : default(T?);
        }
        return result.TryConvertTo<T>(out var f) ? f : default(T?);
    }

    /// <summary>
    /// Call the function asynchronously with default compile context
    /// </summary>
    public Task<T?> CallAsync<T>(SchemaContext context, object?[] args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        => CallAsync<T, CompileContext>(context, args, rType, mode, token);

    #endregion

    #region Utility

    // Call async function
    static T? CallAsyncFunc<T>(MethodBase asyncCall, params object[] callArgs)
    {
        Task<T>? task = (Task<T>?)asyncCall.Invoke(null, callArgs);
        return task == null ? default : task.ConfigureAwait(false).GetAwaiter().GetResult();
    }

    // Gets the call async method
    static MethodInfo GetCallAsyncFunc(Type t) => CallAsyncMethodMap.GetOrAdd(t, p => typeof(FunctionType).GetMethod(nameof(CallAsyncFunc), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(p));
    static readonly ConcurrentDictionary<Type, MethodInfo> CallAsyncMethodMap = new();

    // Whether the value type still refers to an unsolved generic parameter
    static bool IsGenericDependent(IValueTypeAccess? type) => type switch
    {
        null => false,
        GenericType => true,
        ArrayType { Element: not null } array => IsGenericDependent(array.Element),
        _ => false
    };

    // static mappings
    private static readonly ConcurrentDictionary<string, MethodInfo> CallConvertNullableExp = new();

    /// <summary>
    /// The runtime cache
    /// </summary>
    private readonly ConcurrentDictionary<Type, ConcurrentDictionary<Type, object>> _runtimeFuncCache = new();

    #endregion
}

#region Inner Type

/// <summary>
/// The expression tree
/// </summary>
public abstract class FunctionNodeExpTree
{
    /// <summary>
    /// The type node
    /// </summary>
    public ValueType? ValueType { get; set; }
}

/// <summary>
/// The function node argument
/// </summary>
public class FunctionNodeArgument : FunctionNodeExpTree, IPropertyProvider
{
    #region Data

    /// <summary>
    /// The argument name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The argument type
    /// </summary>
    public required string Type { get; init; }
    
    /// <summary>
    /// The argument is required
    /// </summary>
    public bool Require { get; init; }

    /// <summary>
    /// Whether params argument
    /// </summary>
    public bool? Variadic { get; init; }

    /// <summary>
    /// The default value
    /// </summary>
    public object? Default { get; init; }

    /// <summary>
    /// The func argument
    /// </summary>
    private FuncArg? _source;

    #endregion
    
    #region Methdos

    /// <summary>
    /// Gets the property of the argument
    /// </summary>
    public T? GetProperty<T>() where T : class, IProperty => _source?.GetProperty<T>();

    /// <summary>
    /// Gets the properties of the argument
    /// </summary>
    public IEnumerable<T> GetProperties<T>() where T : IProperty => _source?.GetProperties(typeof(T)).OfType<T>() ?? [];
    
    #endregion
    
    #region Conversion

    public static implicit operator FunctionNodeArgument(FuncArg arg)
    {
        return new FunctionNodeArgument
        {
            Name = arg.Name,
            Type = arg.Type,
            Variadic = arg.GetProperty<Variadic>()?.Value,
            Require = arg.GetProperty<Require>()?.GetValue<bool>() ?? false,
            Default = arg.GetProperty<Default>()?.Value,
            _source = arg
        };
    }
    
    #endregion
}

/// <summary>
/// The function node expression
/// </summary>
public class FunctionNodeExpression : FunctionNodeExpTree
{
    #region Data
    
    /// <summary>
    /// The expression name, normally be E1, E2, E3.
    /// </summary>
    public string Name { get; internal init; } = string.Empty;

    /// <summary>
    /// The function to be called.
    /// </summary>
    public string Func { get; internal init; } = string.Empty;

    /// <summary>
    /// The function used to map array elements
    /// </summary>
    public ApplyMode? Mode { get; init; } = ApplyMode.Call;

    /// <summary>
    /// The namespace.
    /// </summary>
    public string Return { get; internal init; } = string.Empty;

    /// <summary>
    /// The argument list, should be exp name or argument name.
    /// </summary>
    public CallArg[] Args { get; init; } = [];

    #endregion

    #region State

    /// <summary>
    /// The status
    /// </summary>
    public string? Status { get; set; }

    #endregion

    #region Relationship

    /// <summary>
    /// The function node
    /// </summary>
    public FunctionType? FuncNode { get; set; }

    #endregion

    #region Conversion

    public static implicit operator FunctionNodeExpression(FuncExp exp)
    {
        return new FunctionNodeExpression
        {
            Name = exp.Name,
            Return = exp.Return,
            Mode = exp.Call.Mode,
            Func = exp.Call.Func,
            Args = exp.Call.Args,
        };
    }

    #endregion
}

#endregion

public static class FunctionTypeExtensions
{
    /// <summary>
    /// Call the function with arguments and given generic type
    /// </summary>
    /// <param name="context">The schema context</param>
    /// <param name="node">The function schema node</param>
    /// <param name="args">The arguments</param>
    /// <param name="rType">The return type</param>
    /// <param name="mode">The function apply mode</param>
    /// <returns>The result</returns>
    public static Task<JsonNode?> CallFunctionAsync(this SchemaContext context, FunctionType node, JsonArray args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        => node.CallAsync<JsonNode>(context, args.Select(object? (p) => p).ToArray(), rType, mode, token);

    /// <summary>
    /// Call the function with arguments and given generic type
    /// </summary>
    /// <param name="context">The schema context</param>
    /// <param name="name">The function schema name</param>
    /// <param name="args">The arguments</param>
    /// <param name="rType">The return types</param>
    /// <param name="mode">The function apply mode</param>
    /// <returns>The result</returns>
    public static Task<JsonNode?> CallFunctionAsync(this SchemaContext context, string name, JsonArray args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        => CallFunctionAsync<JsonNode>(context, name,  args.Select(object? (p) => p).ToArray(), rType, mode, token);
    
    /// <summary>
    /// Call the function with arguments and given generic type
    /// </summary>
    /// <param name="context">The schema context</param>
    /// <param name="name">The function schema name</param>
    /// <param name="args">The arguments</param>
    /// <param name="rType">The return type</param>
    /// <param name="mode">The function apply mode</param>
    /// <returns>The result</returns>
    public static Task<T?> CallFunctionAsync<T>(this SchemaContext context, string name, object?[] args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        => CallFunctionAsync<T, CompileContext>(context, name, args, rType, mode, token);
    
    /// <summary>
    /// Call the function with arguments and given generic type
    /// </summary>
    /// <param name="context">The schema context</param>
    /// <param name="name">The function schema name</param>
    /// <param name="args">The arguments</param>
    /// <param name="rType">The return type</param>
    /// <param name="mode">The function apply mode</param>
    /// <returns>The result</returns>
    public static async Task<T?> CallFunctionAsync<T, TC>(this SchemaContext context, string name, object?[] args, string? rType = null, ApplyMode mode = ApplyMode.Call, CancellationToken token = default)
        where TC: CompileContext
    {
        FunctionType node = await context.GetNodeTypeAsync<FunctionType>(name, token: token).ConfigureAwait(false) ?? throw new Exception($"Function {name} not found");
        return await node.CallAsync<T, TC>(context, args, rType, mode, token).ConfigureAwait(false);
    }
}