using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Node;
using SchemaNode.Service;
using SchemaNode.Utility;
using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using JsonNode = System.Text.Json.Nodes.JsonNode;

namespace SchemaNode.Runtime;

/// <summary>
/// The function compile context
/// </summary>
public class CompileContext(SchemaContext context, FunctionType function)
{
    #region Private Fields

    // The expression visitors
    private readonly IExpVisitor[] _visitors = context.GetServices<IExpVisitor>()
        .OrderByDescending(v => v.Priority)
        .ToArray();
    
    // the argument parameter expression map
    private readonly Dictionary<string, ParameterExpression> _paramExpMap = new ();
    
    // the variable parameter expression map
    private readonly Dictionary<string, ParameterExpression> _variableExpMap = new ();

    // The compile exp cache for pre-set
    private readonly Dictionary<SchemaExp, Expression> _compiledExpCache = new ();

    // the return label
    private LabelTarget? _returnLabel;
    
    /// <summary>
    /// The context exp
    /// </summary>
    private ParameterExpression? _contextExp;
    
    private const string StructResultExpName = "_structResult";

    #endregion

    #region Properties

    /// <summary>
    /// The schema context
    /// </summary> 
    public readonly SchemaContext Context = context;
    
    /// <summary>
    /// The function type
    /// </summary>
    public readonly FunctionType Function = function;
    
    /// <summary>
    /// The system access
    /// </summary>
    public SystemAccess System => Context.System;

    #endregion
    
    #region Methods
    
    /// <summary>
    /// Generate Semantic Analysis Schema Expressions for the given function type
    /// </summary>
    public virtual async Task<FunctionTypeSchema> VisitFunctionType()
    {
        #region Pre-checks

        if (Function.TryGetRuntimeFuncCache(GetType(), out FunctionTypeSchema? cache))
            return cache!;

        // Require exps
        if (Function is { IsSystemCall: false, Exps.Length: 0 })
        {
            Function.Error = ErrorCodes.FUNC_NO_EXPS;
            throw new FunctionVisitException(ErrorCodes.FUNC_NO_EXPS);
        }

        // Expression cache
        ArgumentExp[] argExps = new ArgumentExp[Function.Args.Length];
        List<VariableExp> results = [];
        Dictionary<string, VariableExp> expMaps = [];
        Dictionary<string, int> accessCount = [];

        #endregion

        #region Arguments

        // Process arguments
        for (int argIdx = 0; argIdx < Function.Args.Length; argIdx++)
        {
            FunctionNodeArgument arg = Function.Args[argIdx];

            // Create argument expression
            argExps[argIdx] = new ArgumentExp(arg.Name, argIdx, arg.Require, arg.Variadic == true && arg.ValueType != null && arg.ValueType is not ArrayType 
                ? (await Context.GetArrayNodeTypeAsync(arg.ValueType).ConfigureAwait(false))! 
                : arg.ValueType!); // for safe
            expMaps[arg.Name] = new VariableExp(arg.Name, argExps[argIdx]);
        }

        #endregion

        #region System Call Direct Return
        
        if (Function.IsSystemCall)
        {
            cache = new FunctionTypeSchema(argExps, [], Function.FuncInfo!.Method!.ReturnType);
            Function.SetRuntimeFuncCache<CompileContext, FunctionTypeSchema>(cache);
            return cache;
        }

        #endregion

        #region Expression

        // Share by helpers
        CollectionRootExp? colSource = null;
        CollectionItemExp? iteratorExp = null;
        HashSet<string> currAccessCount = [];
        foreach (FunctionNodeExpression exp in Function.Exps)
        {
            colSource = null; // share by helpers
            iteratorExp = null;
            currAccessCount.Clear();
            await GenFuncCallExpression(exp).ConfigureAwait(false);
            
            // Merge access count
            foreach (var kv in currAccessCount)
                accessCount[kv] = accessCount.GetValueOrDefault(kv, 0) + 1;
        }

        #endregion

        #region Struct Result Build
        
        // struct build
        if (!results.Last().ValueType.IsAssignableTo(Function.Return))
        {
            if (Function.Return is StructType @struct)
            {
                List<StructFieldExp> fields = [];
                foreach (var f in @struct.GetFields().Where(f => f.DisplayOnly != true))
                {
                    if (GetExpression(f.Name, out SchemaExp? fieldExp))
                    {
                        if (!fieldExp!.ValueType.IsAssignableTo(f.Type!))
                        {
                            Function.Error = ErrorCodes.FUNC_RETURN_MEMBER_NOT_VALID;
                            throw new FunctionVisitException(ErrorCodes.FUNC_RETURN_MEMBER_NOT_VALID);
                        }
                        fields.Add(new StructFieldExp(f.Name, fieldExp));

                        string acc = f.Name.Split('.').First();
                        accessCount[acc] = accessCount.GetValueOrDefault(acc, 0) + 1;
                    }
                    else if (f.Require ?? false)
                    {
                        Function.Error = ErrorCodes.FUNC_RETURN_MEMBER_NOT_VALID;
                        throw new FunctionVisitException(ErrorCodes.FUNC_RETURN_MEMBER_NOT_VALID);
                    }
                }
                results.Add(new VariableExp(StructResultExpName, new StructResultExp(fields.ToArray(), @struct)));
            }
            else
            {
                Function.Error = ErrorCodes.FUNC_WRONG_RETURN;
                throw new FunctionVisitException(ErrorCodes.FUNC_WRONG_RETURN);
            }
        }

        #endregion

        #region Semantic analysis

        // Convert single access variable expression to inline expression
        List<VariableExp> final = [];
        foreach (VariableExp t in results)
        {
            VariableExp varExp = t;
            SchemaExp inner = varExp.Value;

            switch (inner)
            {
                // Function analysis and inline conversion
                case FuncCallExp callExp:
                {
                    varExp = new VariableExp(t.Name, await VisitSchemaExpAsync(
                        new FuncCallExp(callExp.Function, callExp.Args.Select(Inline).ToArray(), 
                            callExp.ValueType, callExp.ApplyMode)).ConfigureAwait(false));
                    expMaps[varExp.Name] = varExp;
                    break;
                }
                
                // Struct result expression
                case StructResultExp resultExp:
                {
                    varExp = new VariableExp(t.Name, new StructResultExp(resultExp.Fields.Select(f 
                        => new StructFieldExp(f.Name, Inline(f.Expression))).ToArray(), resultExp.ValueType));
                    break;
                }
            }

            // Remove the one time access variables
            if (!accessCount.TryGetValue(varExp.Name, out int count) || count == 0 || count > 1)
                final.Add(varExp);
        }

        #endregion

        // Done
        return Function.SetRuntimeFuncCache(GetType(), new FunctionTypeSchema(argExps, final.ToArray(), Function.Return.GetCsharpType()!))!;

        #region Helper
        
        // CombineProperties Collection Root Exp
        CollectionRootExp UnpackCollectionRootExp(CollectionRootExp c)
        {
            var exp = Inline(c.Collection);
            return exp is CollectionRootExp r ? r : new CollectionRootExp(exp, c.ValueType);
        }
        
        // Inline function
        SchemaExp Inline(SchemaExp exp) => exp switch 
        {
            // Inline single access variable expression
            VariableExp v => accessCount.TryGetValue(v.Name, out int vc) && vc == 1 ? expMaps[v.Name].Value : expMaps[v.Name],
            
            // Inline field access expression
            FieldAccessExp f => new FieldAccessExp(Inline(f.Owner), f.FieldName, f.ValueType),
            
            // Collection expression
            CollectionRootExp c => UnpackCollectionRootExp(c),
            
            // Iterator expression
            CollectionItemExp i => new CollectionItemExp(UnpackCollectionRootExp(i.Root), i.ValueType),
            
            // Default expression
            DefaultExp de => new DefaultExp(Inline(de.Inner), de.Default),
                        
            // Already inline
            _ => exp
        };
        
        // Parse field access expression, special for display only field
        SchemaExp? ParseFieldAccess(VariableExp varExp, string[] paths)
        {
            // replace with field access expression
            var type = varExp.ValueType;
            SchemaExp owner = varExp;
            if (type is ArrayType arrayType)
            {
                type = arrayType.Element ?? throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                
                // Only allow one collection root in one function call
                if (colSource != null && colSource.Collection != varExp) throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_COLLECTION);
                colSource ??= new CollectionRootExp(varExp, varExp.ValueType);
                iteratorExp ??= new CollectionItemExp(colSource, type);
                owner = iteratorExp;
            }

            foreach (var fieldName in paths)
            {
                if (type is StructType structType && structType.GetField(fieldName) is { } field)
                {
                    type = field.Type;
                }
                else
                {
                    return null;
                }
            }
            
            return new FieldAccessExp(owner, string.Join(".", paths), type!);
        }

        // Get expression with visit count++ & Field Access support
        bool GetExpression(string name, out SchemaExp? value)
        {
            string[] access = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (expMaps.TryGetValue(access[0], out VariableExp? varExp))
            {
                SchemaExp exp = varExp;
                currAccessCount.Add(access[0]);
                
                if (access.Length > 1)
                {
                    if (ParseFieldAccess(varExp, access.Skip(1).ToArray()) is not { } fieldExp)
                    {
                        value = null;
                        return false;
                    }
                    exp = fieldExp;
                }

                value = exp;
                return true;
            }
            value = null;
            return false;
        }
        
        // Gen function call expression
        async Task GenFuncCallExpression(FunctionNodeExpression exp) {
            
            // reset status
            exp.Status = null;
            
            #region Name
            
            // Require name
            if (string.IsNullOrWhiteSpace(exp.Name))
            {
                exp.Status = ErrorCodes.FUNC_EXP_NO_NAME;
                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_NO_NAME);
            }
            // No duplicate name
            else if (expMaps.ContainsKey(exp.Name))
            {
                exp.Status = ErrorCodes.FUNC_EXP_DUPLICATE_NAME;
                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_DUPLICATE_NAME);
            }
            
            #endregion

            #region Func
            
            // Validate func
            if ((exp.FuncNode ?? (!string.IsNullOrWhiteSpace(exp.Func) ? await Context.GetNodeTypeAsync(exp.Func).ConfigureAwait(false) : null)) is not FunctionType expFuncType)
            {
                exp.Status = ErrorCodes.FUNC_EXP_WRONG_FUNC;
                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_FUNC);
            }
            exp.FuncNode = expFuncType;
            SchemaFuncInfo? expFuncInfo = await expFuncType.GetSchemaFuncInfoAsync(Context).ConfigureAwait(false);
            if (expFuncInfo is null)
            {
                exp.Status = ErrorCodes.FUNC_EXP_WRONG_FUNC;
                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_FUNC);
            }

            #endregion
            
            #region Result Type & Generic
            
            // Generic types
            IValueTypeAccess[] genericTypes = expFuncType.Generics?.Select(g => new GenericType{ Name = g.Name } as IValueTypeAccess).ToArray() ?? [];

            // Validate return value
            exp.ValueType ??= !string.IsNullOrWhiteSpace(exp.Return) ? await Context.GetNodeTypeAsync<ValueType>(exp.Return).ConfigureAwait(false) : null;
            if (exp.ValueType == null)
            {
                exp.Status = ErrorCodes.FUNC_WRONG_RETURN;
                throw new FunctionVisitException(ErrorCodes.FUNC_WRONG_RETURN);
            }

            // Match types
            ValueType funcRetType = exp.ValueType; // func return type may not contains exp return type, require exp type check
            bool isColExp = (exp.Mode ?? ApplyMode.Call) != ApplyMode.Call;

            // Check call type for return value, can't do it in visitor since we need generic type info
            switch (exp.Mode)
            {
                case ApplyMode.Map:
                {
                    if (exp.ValueType is ArrayType { Element: not null } arrayType)
                    {
                        funcRetType = arrayType.Element;
                    }
                    else
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_RETURN;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_RETURN);
                    }
                    break;
                }
                case ApplyMode.Reduce:
                {
                    if (expFuncType.Args.Length is 0 or > 2)
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_FUNC;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_FUNC);
                    }
                    break;
                }
                case ApplyMode.First:
                case ApplyMode.Last:
                {
                    if (exp.ValueType is ArrayType)
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_RETURN;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_RETURN);
                    }
                    funcRetType = System.Bool;
                    break;
                }
                case ApplyMode.Filter:
                {
                    if (exp.ValueType is ArrayType { Element: not null })
                    {
                        // pass
                    }
                    else
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_RETURN;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_RETURN);
                    }
                    funcRetType = System.Bool;
                    break;
                }
                case ApplyMode.Count:
                {
                    if (exp.ValueType is not IntType)
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_RETURN;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_RETURN);
                    }
                    funcRetType = System.Bool;
                    break;
                }
                case ApplyMode.All:
                case ApplyMode.Any:
                {
                    if (exp.ValueType is not BoolType)
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_RETURN;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_RETURN);
                    }
                    funcRetType = System.Bool;
                    break;
                }
            }

            // Parse generic return type
            ParseGenericType(expFuncInfo.Return, expFuncType.Return, funcRetType, true);

            #endregion

            #region Args
            
            // build call arguments
            // check exp call first, get schema type for generic type
            SchemaExp[] args = new SchemaExp[expFuncType.Args.Length];

            // Check exp access first for generic types
            for (int i = 0; i < expFuncType.Args.Length; i++)
            {
                var arg = exp.Args.ElementAtOrDefault(i);
                if (string.IsNullOrWhiteSpace(arg?.Source)) continue;
                if (!GetExpression(arg.Source, out SchemaExp? argExp))
                {
                    exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                    throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                }
                arg.ValueType ??= !string.IsNullOrWhiteSpace(arg.Type) ? await Context.GetNodeTypeAsync<ValueType>(arg.Type).ConfigureAwait(false) : argExp!.ValueType;
                await SetArgExp(i, argExp).ConfigureAwait(false);
            }
            
            // Check const value
            for (int i = 0; i < expFuncType.Args.Length; i++)
            {
                FunctionNodeArgument argDef = expFuncType.Args[i];
                var arg = exp.Args.ElementAtOrDefault(i);
                if (!string.IsNullOrWhiteSpace(arg?.Source)) continue;

                // Validate type
                if (arg != null)
                {
                    arg.ValueType ??= !string.IsNullOrWhiteSpace(arg.Type) ? await Context.GetNodeTypeAsync<ValueType>(arg.Type).ConfigureAwait(false) : ParseGenericType(expFuncInfo.Args[i], argDef.ValueType);
                    if (arg.ValueType == null)
                    {
                        exp.Status = ErrorCodes.FUNC_ARG_WRONG_TYPE;
                        throw new FunctionVisitException(ErrorCodes.FUNC_ARG_WRONG_TYPE);
                    }
                }

                // Const expression
                await SetArgExp(i, arg?.Value == null ? null : new ConstantExp(arg.ValueType!.Create(Context, arg.Value))).ConfigureAwait(false);
            }

            // For params
            {
                var argDef = expFuncType.Args.LastOrDefault();
                if (argDef?.Variadic == true)
                {
                    var paramType = ParseGenericType(expFuncInfo.Args.Last(), argDef.ValueType);
                    if (paramType is ArrayType arrayType)
                        paramType = arrayType.Element;

                    // expands the arguments
                    if (exp.Args.Length > expFuncType.Args.Length)
                    {
                        SchemaExp[] expandArgs = new SchemaExp[exp.Args.Length];
                        for (int i = 0; i < args.Length; i++) expandArgs[i] = args[i];
                        args = expandArgs;
                    }

                    for (int j = expFuncType.Args.Length; j < exp.Args.Length; j++)
                    {
                        var arg = exp.Args[j];

                        if (!string.IsNullOrWhiteSpace(arg.Source))
                        {
                            if (!GetExpression(arg.Source, out SchemaExp? argExp))
                            {
                                exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                            }
                            arg.ValueType ??= !string.IsNullOrWhiteSpace(arg.Type) ? await Context.GetNodeTypeAsync<ValueType>(arg.Type).ConfigureAwait(false) : paramType;
                            await SetArgExp(j, argExp).ConfigureAwait(false);
                        }
                        else
                        {
                            if (arg.Value == null) continue;

                            arg.ValueType ??= !string.IsNullOrWhiteSpace(arg.Type) ? await Context.GetNodeTypeAsync<ValueType>(arg.Type).ConfigureAwait(false) : paramType;
                            if (arg.ValueType == null)
                            {
                                exp.Status = ErrorCodes.FUNC_ARG_WRONG_TYPE;
                                throw new FunctionVisitException(ErrorCodes.FUNC_ARG_WRONG_TYPE);
                            }
                            await SetArgExp(j, new ConstantExp(arg.ValueType.Create(Context, arg.Value))).ConfigureAwait(false);
                        }
                    }
                }
            }

            #endregion

            #region Variable

            // Validate collection exp
            if (isColExp && colSource == null)
            {
                exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
            }

            // build function call expression
            VariableExp callVarExp = new VariableExp(exp.Name, new FuncCallExp(expFuncType, args, exp.ValueType!, exp.Mode ?? ApplyMode.Call));

            // Add to maps
            expMaps[exp.Name] = callVarExp;
            results.Add(callVarExp); // reduce later

            return;

            #endregion

            #region Helper
            
            // Set argument expression
            async Task SetArgExp(int index, SchemaExp? chkArgExp = null)
            {
                // Gets the argument definition
                FunctionNodeArgument? argDef = expFuncType.Args.ElementAtOrDefault(index);
                TypeDetail? argInfo = expFuncInfo.Args.ElementAtOrDefault(index);
                if (argDef == null)
                {
                    argDef = expFuncType.Args.LastOrDefault();
                    if (argDef?.Variadic != true) return;
                    argInfo = expFuncInfo.Args.LastOrDefault();
                }

                SchemaExp? argExp = chkArgExp;
                
                // Params type check
                IValueTypeAccess? argType = argDef.ValueType;
                if (argDef.Variadic == true && argType is ArrayType arrayType)
                    argType = arrayType.Element;
                
                // Collection expression check
                if (isColExp && argType is not ArrayType && (
                        argExp?.ValueType is ArrayType { Element: not null } || 
                        argExp is FieldAccessExp { Owner: CollectionItemExp }))
                {
                    // If has CollectionItemExp exp, the colSource must exist
                    if (colSource == null)
                    {
                        colSource = new CollectionRootExp(argExp, argExp.ValueType!);
                        iteratorExp = new CollectionItemExp(colSource, argExp.ValueType is ArrayType at ? at.Element! : argExp.ValueType!);
                        argExp = iteratorExp;
                    }
                    else if (colSource.Collection is VariableExp && ( colSource.Collection == argExp ||
                                 argExp is FieldAccessExp{ Owner: CollectionItemExp iterExp } && iterExp.Root == colSource))
                    {
                        if (argExp is not FieldAccessExp) argExp = iteratorExp; // direct use iterator exp
                    }
                    else
                    {
                        exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                        throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                    }
                }

                // unpack variadic array
                if (!isColExp && argDef.Variadic == true && argExp?.ValueType is ArrayType arr && argDef.ValueType is not ArrayType)
                    argExp = new UnpackVariadicExp(argExp);

                // Gets the argument type
                argType = ParseGenericType(argInfo!, argDef.ValueType, argExp?.ValueType);
                if (argType == null)
                {
                    exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                    throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                }
                if (argDef.Variadic == true && argExp == null) return;

                // Default expression & not iterator exp
                if (argDef.Default != null && argExp is not CollectionItemExp && argExp is not CollectionRootExp && argExp is not FieldAccessExp { Owner: CollectionItemExp } && argExp is not UnpackVariadicExp)
                {
                    if (argExp == null)
                    {
                        argExp = new ConstantExp(argType.Create(Context, argDef.Default));
                    }
                    else
                    {
                        argExp = new DefaultExp(argExp, argType.Create(Context, argDef.Default));
                    }
                }
                                
                // Nullable check
                if (argExp == null && argDef.Require)
                {
                    exp.Status = ErrorCodes.FUNC_EXP_WRONG_ARGS;
                    throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);
                }

                // Record argument expression
                else
                {
                    args[index] = argExp ?? new NullExp(argType);
                }
            }

            // Sets generic type
            IValueTypeAccess? ParseGenericType(TypeDetail typeInfo, IValueTypeAccess? origin = null, IValueTypeAccess? genType = null, bool isReturn = false)
            {
                if (typeInfo.IsGenericParameter || origin is GenericType)
                {
                    int idx = typeInfo.IsGenericParameter
                        ? Array.FindIndex(expFuncInfo.Generics, g => typeInfo.CoreType == g.CoreType) 
                        : origin is GenericType go ? (expFuncType.Generics?.FindIndex(g => g.Name == go.Name) ?? -1) : -1;
                    var rGenType = (genType as ArrayType)?.Element ?? genType;
                    if (idx < 0 || genericTypes[idx] is not GenericType && rGenType != null && rGenType is not GenericType && !rGenType.IsAssignableTo(genericTypes[idx]))
                    {
                        exp.Status = isReturn ? ErrorCodes.FUNC_WRONG_RETURN : ErrorCodes.FUNC_EXP_WRONG_ARGS;
                        throw new FunctionVisitException(exp.Status);
                    }
                    if (rGenType != null && rGenType is not GenericType && genericTypes[idx] is GenericType)
                        genericTypes[idx] = rGenType;
                    if (typeInfo.AnyArray && genType is ArrayType) return genType;
                    if (genericTypes[idx] is GenericType) return genericTypes[idx];
                    return typeInfo.AnyArray ? GetArrayType(genericTypes[idx]) : genericTypes[idx];
                }
                else
                {
                    if (origin == null || genType == null || genType.IsAssignableTo(origin)) return origin ?? genType;
                    exp.Status = isReturn ? ErrorCodes.FUNC_WRONG_RETURN : ErrorCodes.FUNC_EXP_WRONG_ARGS;
                    throw new FunctionVisitException(exp.Status);
                }
            }
            
            #endregion
        }

        #endregion
    }

    /// <summary>
    /// Visit schema expression with all visitors
    /// </summary>
    public virtual async Task<SchemaExp> VisitSchemaExpAsync(SchemaExp exp)
    {
        foreach (IExpVisitor visitor in _visitors)
            exp = await visitor.VisitExpAsync(this, exp).ConfigureAwait(false) ?? exp;
        return exp;
    }
    
    /// <summary>
    /// Compile the function to dynamic method
    /// </summary>
    public async Task<Delegate?> CompileAsync()
    {
        if (Function.TryGetRuntimeFuncCache<Delegate?>(GetType(), out Delegate? del))
            return del!;
        
        // Prepare
        try
        {
            FunctionTypeSchema funcSchema = await VisitFunctionType().ConfigureAwait(false);
            
            // Prepare
            var paramExps = new ParameterExpression[funcSchema.Args.Length + 1];

            // Build the parameters, no generic type for custom methods
            // Always add SchemaContext as the first parameters for inner call
            _contextExp = Expression.Parameter(typeof(SchemaContext));
            paramExps[0] = _contextExp; 
            for (int i = 0; i < funcSchema.Args.Length; i++)
            {
                ArgumentExp arg = funcSchema.Args[i];
                Type argType = arg.ValueType.GetCsharpType(!arg.Require) ?? throw new Exception($"The {Function.Name} can't be compiled - expression compile failed");

                // A variadic argument accepts all the trailing values as one array, the same as the
                // params parameter of a system function
                if (Function.Args.ElementAtOrDefault(arg.Index)?.Variadic == true)
                {
                    Type eleType = (arg.ValueType is ArrayType arr ? arr.Element?.GetCsharpType() : arg.ValueType.GetCsharpType()) ?? typeof(object);
                    argType = eleType.MakeArrayType();
                }

                ParameterExpression paramExp = Expression.Parameter(argType);
                paramExps[i + 1] = paramExp;
                _paramExpMap[arg.Name] = paramExp;
            }

            // Expression Tree -> Function Body
            List<Expression> expBlocks = [];
            _returnLabel = funcSchema.Exps.Any(e => e.Value is BreakExp) ? Expression.Label(funcSchema.Return) : null;
            
            ParameterExpression? finalVar = null;
            foreach (VariableExp exp in funcSchema.Exps)
            {
                Expression? result = await CompileSchemaExpAsync(exp.Value).ConfigureAwait(false);
                if (result == null) throw new Exception($"The {Function.Name} can't be compiled - expression {exp.Name} compile failed");

                // exp = result
                ParameterExpression expRes = Expression.Parameter(result.Type);
                _variableExpMap.Add(exp.Name, expRes);
                
                // Logger @TODO
                //if (exp is FunctionNodeExpression callExp)
                //    expBlocks.Add(Expression.Call(paramExps[0], typeof(SchemaContext).GetMethod(nameof(SchemaContext.LogInformation))!, Expression.Constant($"Calling expression {callExp.Name}")));
                expBlocks.Add(Expression.Assign(expRes, result));
                finalVar = expRes;
            }
            
            if (finalVar == null) throw new Exception($"The {Function.Name} can't be compiled - no expression found");

            // Conversion last type
            Type lastType = funcSchema.Return;
            if (lastType != finalVar.Type)
            {
                ParameterExpression convExp = Expression.Variable(lastType, "_final");
                _variableExpMap.Add("_final", convExp);
                expBlocks.Add(Expression.Assign(convExp, ConvertExp(lastType, finalVar)));
                finalVar = convExp;
            }

            // Handle return label if existed
            if (_returnLabel != null)
            {
                expBlocks.Add(Expression.Return(_returnLabel, finalVar));
                expBlocks.Add(Expression.Label(_returnLabel, Expression.Default(_returnLabel.Type)));
            }

            // Build block
            BlockExpression blockExpr = Expression.Block(_variableExpMap.Values.ToArray(), expBlocks);

            // Build the dynamic method
            return Function.SetRuntimeFuncCache(GetType(), CompileMethod(lastType, paramExps, blockExpr));
        }
        catch (Exception ex)
        {
            Context.LogError(ex, "Failed to compile function {FunctionName}", Function.Name);
        }

        return null;
    }
    
    /// <summary>
    /// Get schema type by name
    /// </summary>
    /// <param name="schemaName"></param>
    /// <returns></returns>
    public Task<NodeType?> GetSchemaTypeAsync(string schemaName) => Context.GetNodeTypeAsync(schemaName);
    
    /// <summary>
    /// Gets the schema node of specific type
    /// </summary>
    public Task<T?> GetSchemaTypeAsync<T>(string schemaName) where T : NodeType => Context.GetNodeTypeAsync<T>(schemaName);
        
    /// <summary>
    /// Gets the array type for the element type
    /// </summary>
    /// <param name="elementType"></param>
    /// <returns></returns>
    public ArrayType? GetArrayType(IValueTypeAccess elementType) => Context.GetArrayNodeTypeAsync(elementType).ConfigureAwait(false).GetAwaiter().GetResult();
    
    /// <summary>
    /// Compile the schema expression to Expression
    /// </summary>
    public virtual async Task<Expression> CompileSchemaExpAsync(SchemaExp exp, Type? expectedType = null)
    {
        expectedType ??= exp.ValueType.GetCsharpType()!;
        if (_compiledExpCache.TryGetValue(exp, out Expression? cachedExp))
            return ConvertExp(expectedType, cachedExp);
        
        #region Apply visitors
        
        for (int i = _visitors.Length - 1; i >= 0; i--)
        {
            Expression? resExp = await _visitors[i].CompileExpAsync(this, exp, expectedType).ConfigureAwait(false);
            if (resExp != null) 
                return ConvertExp(expectedType, resExp);
        }
        
        #endregion 
        
        #region specific expressions
        
        switch (exp)
        {
            // Argument
            case ArgumentExp ae:
                return GetParameterExpression(ae.Name);
            
            // Variable
            case VariableExp ve:
                return GetParameterExpression(ve.Name);
                        
            // Iterator
            case CollectionRootExp:
                throw new NotImplementedException("IteratorExpression compilation must be handled in visitor.");
                
            // { a, b, c }
            case StructResultExp structExp:
            {
                // Locate the constructor by its exact parameter types: the signature carries an
                // optional schema context and a params property provider array.
                ConstructorInfo structNodeCtor = typeof(StructNode).GetConstructor([
                    typeof(ISchemaContext), typeof(StructType), typeof(object), typeof(IValueAccess), typeof(IPropertyProvider[])
                ]) ?? throw new FunctionVisitException(ErrorCodes.FUNC_EXP_WRONG_ARGS);

                // The struct result is a detached value: no schema context, no value and no parent
                var resultVar = Expression.Variable(typeof(StructNode));
                List<Expression> blockExps = [
                    Expression.Assign(resultVar, Expression.New(structNodeCtor,
                        Expression.Constant(null, typeof(ISchemaContext)),
                        Expression.Convert(Expression.Constant(structExp.ValueType), typeof(StructType)),
                        Expression.Constant(null, typeof(object)),
                        Expression.Constant(null, typeof(IValueAccess)),
                        Expression.Constant(Array.Empty<IPropertyProvider>(), typeof(IPropertyProvider[]))))
                ];
                MethodInfo objectAdd = typeof(StructNode).GetMethod(nameof(StructNode.TrySetFieldValue))!;
                foreach (var fieldExp in structExp.Fields)
                    blockExps.Add(Expression.Call(resultVar, objectAdd, Expression.Constant(fieldExp.Name, typeof(string)), ConvertExp(typeof(Object), await CompileSchemaExpAsync(fieldExp.Expression).ConfigureAwait(false))));
                blockExps.Add(resultVar); // as the result
                
                return Expression.Block([resultVar], blockExps);
            }
        }
        
        #endregion

        #region Function Arguments

        // Default Function Call
        if (exp is not FuncCallExp funcCallExp) return Expression.Empty();

        // function validate
        SchemaFuncInfo callFuncInfo = await funcCallExp.Function.GetSchemaFuncInfoAsync(Context).ConfigureAwait(false) ?? throw new Exception($"The function call {funcCallExp.Function.Name} can't be compiled");
        int useContext = (callFuncInfo.Sign & FunctionFlags.Context) > 0 ? 1 : 0;

        // Prepare the call arguments
        Expression[] callArgs = new Expression[funcCallExp.Args.Length + useContext];

        // Records the arguments that are an unpacked variadic collection
        bool[] unpackArgs = new bool[funcCallExp.Args.Length];
        if (useContext > 0) callArgs[0] = _contextExp!;

        // Prepare the call arguments
        for (int i = 0; i < funcCallExp.Args.Length; i++)
        {
            SchemaExp leaf = funcCallExp.Args[i];

            // The unpacked variadic collection keeps the whole array, it is spread into the
            // trailing arguments when the params argument is combined
            if (leaf is UnpackVariadicExp unpackExp)
            {
                unpackArgs[i] = true;
                callArgs[useContext + i] = ToArrayExp(await CompileSchemaExpAsync(unpackExp.Array).ConfigureAwait(false));
                continue;
            }

            if (leaf is CollectionRootExp)
                throw new Exception("IteratorExpression must be used in non-call exp.");

            // The trailing variadic arguments share the last declaration
            FunctionNodeArgument funcArg = funcCallExp.Function.Args.ElementAtOrDefault(i) ?? funcCallExp.Function.Args.Last();
            Type callType = (funcArg.ValueType is GenericType ? funcCallExp.Args[i].ValueType : funcArg.ValueType)
                            ?.GetCsharpType(!funcArg.Require) ?? throw new Exception($"The expression {i} argument type not valid.");

            // default
            callArgs[useContext + i] = ConvertExp(callType, await CompileSchemaExpAsync(leaf, callType).ConfigureAwait(false));
        }

        // Prepare the function
        MethodInfo callMethod = callFuncInfo.Method!;
        // bool hasClosure = callFuncInfo.DynamicMethod != null && callFuncInfo.DynamicMethod.HasClosure();
        Type expReturnType = exp.ValueType.GetCsharpType((callFuncInfo.Sign & FunctionFlags.NullableRet) > 0)!;
        Type expRetElement = funcCallExp.ApplyMode is ApplyMode.Map && exp.ValueType is ArrayType arr
            ? arr.Element!.GetCsharpType()!
            : expReturnType;

        // Make generic method for system defined methods
        Type?[] genTypes = callFuncInfo.Generics.Select(p =>
        {
            TypeDetail? info = null;
            Type? type = null;
            if (callFuncInfo.Return.CoreType == p.CoreType)
            {
                info = callFuncInfo.Return;
                type = expRetElement.GetNotNullType();
            }
            else
            {
                for (int j = 0; j < callFuncInfo.Args.Length; j++)
                {
                    TypeDetail sInfo = callFuncInfo.Args[j];
                    if (sInfo.CoreType != p.CoreType) continue;
                    info = sInfo;
                    type = callArgs[j + useContext].Type.GetNotNullType();
                    break;
                }
            }

            if (info == null || type == null) throw new InvalidOperationException($"The function call {funcCallExp.Function.Name} can't be compiled");
            if (info.Array && type.IsSZArray) return type.GetElementType();
            if ((info.List || info.Enumerable) && type.GetGenericArguments() is { Length: > 0} args) return args[0];
            if (p.Nullable) type = type.GetNullableType();
            return type;
        }).ToArray();
        
        // Generate generic method
        if ((callFuncInfo.Sign & FunctionFlags.Immutable) > 0 && (callFuncInfo.Sign & FunctionFlags.Generic) > 0)
        {
            // Generate the generic method
            string genSign = string.Join('|', genTypes.Select(p => (Nullable.GetUnderlyingType(p!) ?? p!).FullName));
            callMethod = callFuncInfo.GenericMethods.GetOrAdd(genSign, _ => callFuncInfo.Method!.MakeGenericMethod(genTypes!));
        }
        
        // Use remote call
        else if ((callFuncInfo.Sign & FunctionFlags.Remote) > 0)
        {
            // Generate the call
            var convCallArgs = new Expression[callArgs.Length + (useContext > 0 ? 2 : 3)];
            convCallArgs[0] = _contextExp!;
            convCallArgs[1] = Expression.Constant(callFuncInfo.Name);
            convCallArgs[2] = Expression.Constant(genTypes);
            if (useContext > 0)
            {
                for (int i = 1; i < callArgs.Length; i++)
                    convCallArgs[i + 2] = callArgs[i];
            }
            else
            {
                for (int i = 0; i < callArgs.Length; i++)
                    convCallArgs[i + 3] = callArgs[i];
            }

            callArgs = convCallArgs;
            int count = callArgs.Length - 3;
            callMethod = typeof(CompileContext).GetMethod($"CallRemoteFunction{count}", BindingFlags.Static | BindingFlags.NonPublic)!;

            // Make generic type
            callMethod = count > 0 ? callMethod.MakeGenericMethod(callArgs.Skip(3).Select(e => e.Type).Prepend(expRetElement).ToArray()) : callMethod;
        }
        
        #endregion

        // Direct call
        if (funcCallExp.ApplyMode == ApplyMode.Call)
        {
            // Reconcile arg types with actual callMethod parameter types.
            // For unconstrained generic T, 'T?' compiles to 'T' in IL, so
            // Nullable<T> args must be unwrapped to T before calling.
            // A compiled function accepts its variadic argument as an array, the same as the params
            // parameter of a system function.
            bool variadicLast = funcCallExp.Function.Args is { Length: > 0 } declaredArgs && declaredArgs[^1].Variadic == true;
            ParameterInfo[] methodParamInfos = callMethod.GetParameters();
            for (int j = 0; j < Math.Min(callArgs.Length, methodParamInfos.Length); j++)
            {
                var param = methodParamInfos[j];
                var paramType = param.ParameterType;

                // combine params here
                if (j == methodParamInfos.Length -1 && (param.IsDefined(typeof(ParamArrayAttribute), false) || variadicLast && paramType.IsSZArray))
                {
                    paramType = paramType.GetElementType()!;

                    // An unpacked variadic collection is expanded into multiple arguments at runtime,
                    // so the trailing arguments are merged with ToArray instead of being nested by
                    // NewArrayInit which can only accept the element type
                    if (Array.IndexOf(unpackArgs, true) >= 0)
                    {
                        Expression[] spreadArgs = new Expression[callArgs.Length - j];
                        for (int k = 0; k < spreadArgs.Length; k++)
                        {
                            spreadArgs[k] = IsUnpackArg(j + k)
                                ? Expression.Convert(callArgs[j + k], typeof(IEnumerable))
                                : Expression.NewArrayInit(paramType, [ToElementExp(j + k, paramType)]);
                        }
                        callArgs[j] = Expression.Call(
                            typeof(CompileContext).GetMethod(nameof(ToArray), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(paramType),
                            Expression.NewArrayInit(typeof(IEnumerable), spreadArgs));
                    }
                    else
                    {
                        Expression[] arrayInits = new Expression[callArgs.Length - j];
                        for (int k = 0; k < arrayInits.Length; k++)
                        {
                            arrayInits[k] = ToElementExp(j + k, paramType);
                        }
                        callArgs[j] = Expression.NewArrayInit(paramType, arrayInits);
                    }
                }
                else if (callArgs[j].Type != paramType)
                    callArgs[j] = ConvertExp(paramType, callArgs[j]);
            }
            var callExp = GenMethodCallExp(callFuncInfo, callMethod, callArgs, expRetElement);
            return expectedType != null ? ConvertExp(expectedType, callExp) : callExp;
        }
        return Expression.Empty();

        #region Helper

        // Whether the call argument is an unpacked variadic collection
        bool IsUnpackArg(int index)
        {
            int argIndex = index - useContext;
            return argIndex >= 0 && argIndex < unpackArgs.Length && unpackArgs[argIndex];
        }

        // Converts the call argument expression to the variadic element type
        Expression ToElementExp(int index, Type elementType)
            => callArgs[index].Type == elementType ? callArgs[index] : ConvertExp(elementType, callArgs[index]);

        #endregion
    }

    /// <summary>
    /// Gets the parameter expression by name
    /// </summary>
    public ParameterExpression GetParameterExpression(string name)
    {
        if (_paramExpMap.TryGetValue(name, out ParameterExpression? paramExp) || _variableExpMap.TryGetValue(name, out paramExp))
            return paramExp;
        throw new KeyNotFoundException($"Parameter '{name}' not found in function.");
    }

    /// <summary>
    /// Gets the return label
    /// </summary>
    public LabelTarget? GetReturnLabel() => _returnLabel;

    /// <summary>
    /// Gets the schema context parameter expression
    /// </summary>
    public ParameterExpression GetContext() => _contextExp!;

    /// <summary>
    /// Set compiled expression to cache
    /// </summary>
    public void SetCompiledExpression(SchemaExp exp, Expression compiledExp) => _compiledExpCache[exp] = compiledExp;

    #endregion
    
    #region Utility Methods

    // Compile the method to delegate
    static Delegate CompileMethod(Type retType, IReadOnlyList<ParameterExpression> paramExps, BlockExpression blockExpr)
    {
        Type[] funcTypes = new Type[paramExps.Count + 1];
        for (int i = 0; i < paramExps.Count; i++)
        {
            funcTypes[i] = paramExps[i].Type;
        }
        funcTypes[paramExps.Count] = retType;
        Type lambdaType = funcTypes.Length switch
        {
            2 => typeof(Func<,>).MakeGenericType(funcTypes),
            3 => typeof(Func<,,>).MakeGenericType(funcTypes),
            4 => typeof(Func<,,,>).MakeGenericType(funcTypes),
            5 => typeof(Func<,,,,>).MakeGenericType(funcTypes),
            6 => typeof(Func<,,,,,>).MakeGenericType(funcTypes),
            7 => typeof(Func<,,,,,,>).MakeGenericType(funcTypes),
            8 => typeof(Func<,,,,,,,>).MakeGenericType(funcTypes),
            9 => typeof(Func<,,,,,,,,>).MakeGenericType(funcTypes),
            10 => typeof(Func<,,,,,,,,,>).MakeGenericType(funcTypes),
            11 => typeof(Func<,,,,,,,,,,>).MakeGenericType(funcTypes),
            12 => typeof(Func<,,,,,,,,,,,>).MakeGenericType(funcTypes),
            13 => typeof(Func<,,,,,,,,,,,,>).MakeGenericType(funcTypes),
            14 => typeof(Func<,,,,,,,,,,,,,>).MakeGenericType(funcTypes),
            15 => typeof(Func<,,,,,,,,,,,,,,>).MakeGenericType(funcTypes),
            16 => typeof(Func<,,,,,,,,,,,,,,,>).MakeGenericType(funcTypes),
            17 => typeof(Func<,,,,,,,,,,,,,,,,>).MakeGenericType(funcTypes),
            _ => throw new ArgumentOutOfRangeException()
        };
        return (Delegate)typeof(CompileContext)
            .GetMethod(nameof(CompileDynamicMethod), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(lambdaType)
            .Invoke(null, [blockExpr, paramExps])!;
    }

    // Convert expression
    public Expression ConvertExp(Type type, Expression exp)
    {
        if (type == exp.Type) return exp;
        if (type.IsAssignableFrom(exp.Type) || exp.Type == typeof(object)) return Expression.Convert(exp, type);

        Expression notNullExp = exp.Type.IsNullable() ? Expression.Call(exp, exp.Type.GetMethod("GetValueOrDefault", Type.EmptyTypes)!) : exp;
        if (type.IsAssignableFrom(notNullExp.Type)) return notNullExp;

        Expression? resExp = null;
        Type notNullType = type.GetNotNullType();
        
        // convert csharp type to schema type node
        if (type.IsAssignableTo(typeof(IValueAccess)))
        {
            string schema = (Context.Runtime as SchemaRuntime)?.GetTypeSchema(exp.Type) ?? throw new Exception($"The type {exp.Type.FullName} can't be converted to schema type node");
            NodeType nodeType = Context.GetNodeTypeAsync(schema).ConfigureAwait(false).GetAwaiter().GetResult() ?? throw new Exception($"The schema type node {schema} not found");
            MethodInfo method = typeof(ValueType).GetMethod(nameof(ValueType.Create))!;
            return Expression.Convert(Expression.Call(Expression.Constant(nodeType), method, notNullExp), type);
        }

        // simple type conversion
        if (!notNullExp.Type.IsAssignableTo(typeof(IValueAccess)))
        {
            resExp = Type.GetTypeCode(notNullType) switch
            {
                TypeCode.Boolean => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToBoolean), [notNullExp.Type])!, notNullExp),
                TypeCode.Char => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToChar), [notNullExp.Type])!, notNullExp),
                TypeCode.SByte => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToSByte), [notNullExp.Type])!, notNullExp),
                TypeCode.Byte => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToByte), [notNullExp.Type])!, notNullExp),
                TypeCode.Int16 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToInt16), [notNullExp.Type])!, notNullExp),
                TypeCode.UInt16 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToUInt16), [notNullExp.Type])!, notNullExp),
                TypeCode.Int32 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToInt32), [notNullExp.Type])!, notNullExp),
                TypeCode.UInt32 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToUInt32), [notNullExp.Type])!, notNullExp),
                TypeCode.Int64 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToInt64), [notNullExp.Type])!, notNullExp),
                TypeCode.UInt64 => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToUInt64), [notNullExp.Type])!, notNullExp),
                TypeCode.Single => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToSingle), [notNullExp.Type])!, notNullExp),
                TypeCode.Double => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToDouble), [notNullExp.Type])!, notNullExp),
                TypeCode.Decimal => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToDecimal), [notNullExp.Type])!, notNullExp),
                TypeCode.DateTime => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToDateTime), [notNullExp.Type])!, notNullExp),
                TypeCode.String => Expression.Call(null, typeof(Convert).GetMethod(nameof(Convert.ToString), [notNullExp.Type])!, notNullExp),
                _ => resExp
            };
        }

        // for complex types
        if (resExp == null)
        {
            MethodInfo method = typeof(Extension).GetMethod(nameof(Extension.Convert), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            resExp = Expression.Convert(Expression.Call(null, method, Expression.Constant(type), notNullExp), type);
        }

        // nullable result
        return notNullType == type
            ? resExp
            : Expression.Condition(Expression.NotEqual(exp, Expression.Constant(null, exp.Type)), resExp, Expression.Constant(null, type));
    }

    // Convert a compiled collection expression into an array of the same element type
    static Expression ToArrayExp(Expression arrayExp)
    {
        if (arrayExp.Type.IsSZArray) return arrayExp;
        Type[] genArgs = arrayExp.Type.GetGenericArguments();
        if (!arrayExp.Type.IsGenericType || genArgs.Length != 1) return arrayExp;

        Type eleType = genArgs[0];
        MethodInfo toArray = typeof(Enumerable).GetMethod(nameof(Enumerable.ToArray))!.MakeGenericMethod(eleType);
        return Expression.Call(null, toArray, Expression.Convert(arrayExp, typeof(IEnumerable<>).MakeGenericType(eleType)));
    }

    // Merge the variadic argument parts into a single array, a null part contributes nothing
    static T[] ToArray<T>(IEnumerable?[] parts)
    {
        List<T> result = [];
        foreach (IEnumerable? part in parts)
        {
            if (part == null) continue;
            foreach (object? item in part)
            {
                result.Add(typeof(T).TryConvert(item, out object? value) && value is T arg ? arg : default!);
            }
        }
        return result.ToArray();
    }

    // Gen method call
    Expression GenMethodCallExp(SchemaFuncInfo callFuncInfo, MethodInfo callMethod, Expression[] callArgs, Type? returnType = null)
    {
        // Call the method
        Expression result;
        if ((callFuncInfo.Sign & FunctionFlags.Async) > 0)
        {
            // Gets the task result
            MethodCallExpression callExp = FillCall(callMethod, callArgs);
            callExp = Expression.Call(callExp, callExp.Type.GetMethod(nameof(Task.GetAwaiter), Type.EmptyTypes)!);
            result = Expression.Call(callExp, callExp.Type.GetMethod(nameof(TaskAwaiter.GetResult), Type.EmptyTypes)!);
        }
        else if ((callFuncInfo.Sign & FunctionFlags.Immutable) > 0)
        {
            result = FillCall(callMethod, callArgs);
        }
        else
        {
            result = GenDynamicCallExp(callMethod.ReturnType, callFuncInfo.DynamicMethod!, callArgs);
        }

        if (returnType != null && returnType != result.Type)
        {
            result = ConvertExp(returnType, result);
        }
        return result;
    }

    // Fill not provided expressions
    static MethodCallExpression FillCall(MethodInfo callMethod, Expression[] callArgs)
    {
        ParameterInfo[] parameterInfos = callMethod.GetParameters();
        if (parameterInfos.Length > callArgs.Length)
        {
            for (int i = callArgs.Length; i < parameterInfos.Length; i++)
            {
                if (parameterInfos[i].HasDefaultValue)
                {
                    callArgs = callArgs.Concat([Expression.Constant(parameterInfos[i].DefaultValue, parameterInfos[i].ParameterType)]).ToArray();
                }
                else
                {
                    callArgs = callArgs.Concat([Expression.Constant(null, parameterInfos[i].ParameterType)]).ToArray();
                }
            }
        }
        return Expression.Call(null, callMethod, callArgs);
    }

    // Gen dynamic method call
    static Expression GenDynamicCallExp(Type retType, Delegate method, Expression[] callArgs)
    {
        // call the dynamic method, skip the mysql expression
        MethodInfo callDynamicMethod = GetCallDynamicFunc(retType, callArgs.Select(p => p.Type).ToArray());
        Expression[] newCallArgs = new Expression[callArgs.Length + 1];
        newCallArgs[0] = Expression.Constant(method);
        for (int i = 0; i < callArgs.Length; i++)
            newCallArgs[i + 1] = callArgs[i];
        return Expression.Call(null, callDynamicMethod, newCallArgs);
    }

    // Compile lambda to method
    static T CompileDynamicMethod<T>(Expression block, params ParameterExpression[] inputs)
        => Expression.Lambda<T>(block, inputs).Compile();


    // Gets the call dynamic func
    static MethodInfo GetCallDynamicFunc(Type ret, params Type[] inputs)
    {
        MethodInfo method = typeof(CompileContext).GetMethod($"CallDynamicFunc{inputs.Length}", BindingFlags.Static | BindingFlags.NonPublic)!;
        return method.MakeGenericMethod(inputs.Prepend(ret).ToArray());
    }
    
    #region CallDynamicFunc

    static TR? CallDynamicFunc<TR>(Delegate del, object[] args)
    {
        var method = del.Method;
        var target = del.Target;
        var parms = method.GetParameters();
        int parmCount = parms.Length;
        bool firstIsClosure = parmCount > 0 && parms[0].ParameterType.FullName == "System.Runtime.CompilerServices.Closure";

        // Case A: static method
        if (method.IsStatic)
        {
            // If static method expects a Closure as first parameter, and we do have a closure target,
            // pass the closure as first arg and invoke with null target.
            if (firstIsClosure && target != null && parmCount == args.Length + 1)
            {
                var newArgs = new object?[args.Length + 1];
                newArgs[0] = target;
                Array.Copy(args, 0, newArgs, 1, args.Length);
                return (TR?)method.Invoke(null, newArgs);
            }

            // If parameter count exactly matches args, call as plain static
            if (parmCount == args.Length)
                return (TR?)method.Invoke(null, args);

            // otherwise fallback to DynamicInvoke (safer but slower)
            return (TR?)del.DynamicInvoke(args);
        }

        // Case B: instance method
        // Normal: instance method => call with target as instance, args contains parmCount
        if (!method.IsStatic)
        {
            if (parmCount == args.Length)
                return (TR?)method.Invoke(target, args);

            // Special: open-instance-like delegate: target == null, but method expects instance as first parameter:
            // if parmCount == args.Length + 1, treat args[0] as the instance
            if (target == null && parmCount == args.Length + 1)
            {
                var newTarget = args[0];
                var remaining = new object?[args.Length - 1];
                Array.Copy(args, 1, remaining, 0, remaining.Length);
                return (TR?)method.Invoke(newTarget, remaining);
            }

            // Fallback to DynamicInvoke
            return (TR?)del.DynamicInvoke(args);
        }

        // Fallback (shouldn't reach here)
        return (TR?)del.DynamicInvoke(args);
    }

    // Call dynamic function
    static TR? CallDynamicFunc1<TR, T1>(Delegate method, T1 arg1)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!]);
    }
    static TR? CallDynamicFunc2<TR, T1, T2>(Delegate method, T1 arg1, T2 arg2)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!]);
    }
    static TR? CallDynamicFunc3<TR, T1, T2, T3>(Delegate method, T1 arg1, T2 arg2, T3 arg3)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!]);
    }
    static TR? CallDynamicFunc4<TR, T1, T2, T3, T4>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!]);
    }
    static TR? CallDynamicFunc5<TR, T1, T2, T3, T4, T5>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!]);
    }
    static TR? CallDynamicFunc6<TR, T1, T2, T3, T4, T5, T6>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!]);
    }
    static TR? CallDynamicFunc7<TR, T1, T2, T3, T4, T5, T6, T7>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!]);
    }
    static TR? CallDynamicFunc8<TR, T1, T2, T3, T4, T5, T6, T7, T8>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!]);
    }
    static TR? CallDynamicFunc9<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!]);
    }
    static TR? CallDynamicFunc10<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!]);
    }
    static TR? CallDynamicFunc11<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11! ]);
    }
    static TR? CallDynamicFunc12<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12! ]);
    }
    static TR? CallDynamicFunc13<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12!, arg13! ]);
    }
    static TR? CallDynamicFunc14<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12!, arg13!, arg14! ]);
    }
    static TR? CallDynamicFunc15<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12!, arg13!, arg14!, arg15!
        ]);
    }
    static TR? CallDynamicFunc16<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12!, arg13!, arg14!, arg15!, arg16!]);
    }
    static TR? CallDynamicFunc17<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, T17>(Delegate method, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16, T17 arg17)
    {
        // Invoke the dynamic method
        return CallDynamicFunc<TR>(method, [arg1!, arg2!, arg3!, arg4!, arg5!, arg6!, arg7!, arg8!, arg9!, arg10!, arg11!, arg12!, arg13!, arg14!, arg15!, arg16!, arg17!]);
    }
    #endregion

    #region Call Server Func

    static TR? GetResult<TR>(JsonNode? token)
    {
        Type tr = typeof(TR);
        bool isNullable = tr.IsSubclassOfGenericType(typeof(Nullable<>));
        tr = isNullable ? tr.GetGenericArguments()[0] : tr;
        if (tr == typeof(JsonArray))
        {
            return token is JsonArray arr ? (TR)(object)arr : isNullable ? (TR?)(object?)null : default;
        }
        else if (tr == typeof(JsonObject))
        {
            return token is JsonObject obj ? (TR) (object) obj : isNullable ? (TR?)(object?)null : default;
        }
        else if (token is JsonValue val)
        {
            return tr == typeof(JsonValue) ? (TR)(object)val : val.GetValue<TR>();
        }
        return isNullable ? (TR?)(object?)null : default;
    }
    
    /// <summary>
    /// Call the data dict function with arguments
    /// </summary>
    static async Task<TR?> CallRemoteFunction0<TR>(SchemaContext context, string name, string? rType) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray(), rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction1<TR, T1>(SchemaContext context, string name, string? rType, T1 v1) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction2<TR, T1, T2>(SchemaContext context, string name, string? rType, T1 v1, T2 v2) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction3<TR, T1, T2, T3>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction4<TR, T1, T2, T3, T4>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction5<TR, T1, T2, T3, T4, T5>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction6<TR, T1, T2, T3, T4, T5, T6>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction7<TR, T1, T2, T3, T4, T5, T6, T7>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction8<TR, T1, T2, T3, T4, T5, T6, T7, T8>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction9<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction10<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction11<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction12<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction13<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12, T13 v13) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12, v13 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction14<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12, T13 v13, T14 v14) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12, v13, v14 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction15<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12, T13 v13, T14 v14, T15 v15) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12, v13, v14, v15 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction16<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12, T13 v13, T14 v14, T15 v15, T16 v16) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12, v13, v14, v15, v16 }, rType).ConfigureAwait(false));
    static async Task<TR?> CallRemoteFunction17<TR, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, T17>(SchemaContext context, string name, string? rType, T1 v1, T2 v2, T3 v3, T4 v4, T5 v5, T6 v6, T7 v7, T8 v8, T9 v9, T10 v10, T11 v11, T12 v12, T13 v13, T14 v14, T15 v15, T16 v16, T17 v17) => GetResult<TR>(await context.CallFunctionAsync(name, new JsonArray { v1, v2, v3, v4, v5, v6, v7, v8, v9, v10, v11, v12, v13, v14, v15, v16, v17 }, rType).ConfigureAwait(false));

    #endregion

    #endregion
}

/// <summary>
/// The function visit result schema
/// </summary>
public record FunctionTypeSchema(ArgumentExp[] Args, VariableExp[] Exps, Type Return);

/// <summary>
/// The function visit exception
/// </summary>
public class FunctionVisitException(string status) : Exception(status)
{
    public string Status { get; } = status;
}
