using System.Reactive;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Property.Core;
using SchemaNode.Schema;
using SchemaNode.Utility;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.Runtime;

/// <summary>
/// The in-memory workflow representation, the runtime of the node.workflow definition.
/// It builds and activates the workflow node graph, the app layer only references this type.
/// </summary>
public sealed class WorkflowType : NodeType
{
    #region Fields

    private WorkflowSchema? _workflowSchema;
    private NodeType[]? _refTypes;
    private WorkflowStepSchema[] _steps => _workflowSchema?.Steps ?? [];
    private BaseWorkflow? _firstNode = null;

    #endregion

    #region Property

    /// <summary>
    /// Whether persistence the workflow
    /// </summary>
    public bool Persistence => _workflowSchema?.Persistence ?? false;

    /// <summary>
    /// Whether the workflow context enable full mode
    /// </summary>
    public bool FullMode => _workflowSchema?.FullMode ?? false;

    /// <summary>
    /// The payload type
    /// </summary>
    public ValueType? Payload { get; private set; }

    /// <summary>
    /// The workflow arguments
    /// </summary>
    public FunctionNodeArgument[] Args { get; private set; } = [];

    /// <summary>
    /// Whether the workflow is forkable
    /// </summary>
    public bool IsForkable => _steps.Any(s => s.Fork == true);

    #endregion

    #region Methods

    /// <inheritdoc />
    public override async Task LoadAsync(SchemaContext context, CancellationToken token = default)
    {
        _workflowSchema = GetProperty<WorkflowProperty>()?.Value;
        if (_workflowSchema == null)
        {
            Error = ErrorCodes.NO_DEFINITION;
            return;
        }

        // Return type
        if (!string.IsNullOrWhiteSpace(_workflowSchema?.Payload))
        {
            ValueType? payloadType = await context.GetNodeTypeAsync<ValueType>(_workflowSchema.Payload, Generics, GenericParams, token: token).ConfigureAwait(false);
            if (payloadType == null || payloadType is GenericType)
            {
                Error ??= WorkflowErrorCodes.WORKFLOW_PAYLOAD_NOT_VALID;
                return;
            }
            Payload = payloadType;
        }

        Args = _workflowSchema?.Args?.Select(a => (FunctionNodeArgument)a).ToArray() ?? [];

        // Argument types
        HashSet<string> existNames = [];
        foreach (FunctionNodeArgument arg in Args)
        {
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

            if (arg.ValueType == null || arg.ValueType is GenericType)
            {
                Error ??= ErrorCodes.FUNC_ARG_WRONG_TYPE;
                return;
            }
        }

        // _steps
        HashSet<NodeType> refTypes = [];
        foreach (var node in _steps)
        {
            var (subRefTypes, err) = await node.LoadPropertiesAsync(context, node.GetProperties(context.Runtime.GetSchemaKindPropertyTypes(SCHEMA_KIND_NODE_WORKFLOW_STEP)).ToArray(), token: token).ConfigureAwait(false);
            Error ??= err;
            if (subRefTypes is { Length: > 0 })
                foreach (var refType in subRefTypes) refTypes.Add(refType);

            var workflowNodeType = await context.GetNodeTypeAsync<WorkflowNodeType>(node.Type, token: token).ConfigureAwait(false);
            if (workflowNodeType is null)
            {
                Error ??= WorkflowErrorCodes.WORKFLOW_NODE_TYPE_NOT_VALID;
                continue;
            }
            node.PayloadValueType = workflowNodeType?.Payload;
        }
        _refTypes = refTypes.Count == 0 ? null : refTypes.ToArray();

        // Validate the graph shape on load, a broken definition must not fail while processing
        HashSet<string> stepNames = new(StringComparer.Ordinal);
        foreach (WorkflowStepSchema node in _steps)
        {
            if (string.IsNullOrWhiteSpace(node.Name) || !stepNames.Add(node.Name))
            {
                Error ??= WorkflowErrorCodes.WORKFLOW_GRAPH_NOT_VALID;
                return;
            }
        }

        int entryCount = 0;
        foreach (WorkflowStepSchema node in _steps)
        {
            if (node.Previous is not { Length: > 0 })
            {
                entryCount++;
                continue;
            }

            foreach (string previous in node.Previous)
            {
                if (stepNames.Contains(previous)) continue;
                Error ??= WorkflowErrorCodes.WORKFLOW_GRAPH_NOT_VALID;
                return;
            }
        }

        // should have only one entry node, no entry means a cycle
        if (_steps.Length > 0 && entryCount != 1)
            Error ??= WorkflowErrorCodes.WORKFLOW_GRAPH_NOT_VALID;
    }

    public override void Unload()
    {
        _firstNode = null;
        Payload = null;
        Args = [];
        _refTypes = null;
    }

    /// <summary>
    /// Gets the reference types
    /// </summary>
    public override IEnumerable<NodeType> GetReferenceTypes()
    {
        if (Payload != null)
            yield return Payload;

        if (Args is { Length: > 0 })
            foreach (var arg in Args)
                if (arg.ValueType is not null)
                    yield return arg.ValueType;

        foreach (var node in _steps)
            if (node.PayloadValueType != null)
                yield return node.PayloadValueType;

        if (_refTypes != null)
            foreach (var node in _refTypes)
                yield return node;
    }

    /// <summary>
    /// Init the workflow context
    /// </summary>
    public Task<WorkflowContext?> ProcessWorkflowAsync(SchemaContext context, Action<WorkflowLog> logHandler, CancellationToken token = default)
        => ProcessWorkflowAsync(context, null, Observer.Create(logHandler), token);

    /// <summary>
    /// Init the workflow context
    /// </summary>
    public Task<WorkflowContext?> ProcessWorkflowAsync(SchemaContext context, object?[] args, Action<WorkflowLog> logHandler, CancellationToken token = default)
        => ProcessWorkflowAsync(context, args, Observer.Create(logHandler), token);

    /// <summary>
    /// Init the workflow context
    /// </summary>
    public async Task<WorkflowContext?> ProcessWorkflowAsync(SchemaContext context, object?[]? args = null, IObserver<WorkflowLog>? logObserver = null, CancellationToken token = default)
    {
        if (Error != null || IsGenericDefinition) return null;

        try
        {
            if (_firstNode is null)
            {
                // init the workflow nodes
                List<BaseWorkflow> topNodes = [];
                Dictionary<string, BaseWorkflow> workflows = [];

                foreach (var node in _steps)
                {
                    if (token.IsCancellationRequested) return null;
                    var workflowType = await context.GetNodeTypeAsync(node.Type, token: token).ConfigureAwait(false) as WorkflowNodeType;
                    Type csharpType = workflowType?.GetCsharpType() ?? throw new InvalidOperationException($"BaseWorkflow type {node.Type} not found");

                    // All constructors parameters goto state, init directly
                    BaseWorkflow wNode = (BaseWorkflow)Activator.CreateInstance(csharpType)!;
                    wNode.Name = node.Name;
                    wNode.Fork = node.Fork ?? false;
                    wNode.ForkKey = node.ForkKey?.ToArray();
                    wNode.UnCancelable = node.UnCancelable ?? false;
                    wNode.CancelPre = node.CancelPre ?? false;
                    wNode.SavePayload = node.SavePayload ?? false;

                    // payload type
                    if (node.PayloadValueType != null)
                        wNode.PayloadType = node.PayloadValueType;

                    // state
                    if (workflowType.State != null && node.State != null && !node.State.IsEmpty())
                    {
                        var stateType = workflowType.State?.GetCsharpType();
                        if (stateType != null)
                            csharpType.GetProperty(nameof(WorkflowNodeType.State), BindingFlags.Public | BindingFlags.Instance)
                                ?.SetValue(wNode, stateType.TryConvert(node.State, out var result) ? result : null);
                    }

                    // details
                    await wNode.LoadAsync(context, node, token).ConfigureAwait(false);
                    Error ??= node.Error;

                    // args
                    if (workflowType.Args is { Length: > 0 })
                    {
                        wNode.Args = new CallArg[workflowType.Args.Length];
                        //if (node.Args == null || node.Args.Length != workflowType.Args.Length)
                        //    throw new InvalidOperationException($"BaseWorkflow node {node.Name} arguments count mismatch, expected {workflowType.Args.Length} but got {node.Args?.Length ?? 0}");
                        for (int i = 0; i < workflowType.Args.Length; i++)
                        {
                            var argDef = workflowType.Args[i];
                            var argNode = node.Args?.ElementAtOrDefault(i);
                            if (argNode is null && argDef.Require)
                                throw new InvalidOperationException($"BaseWorkflow node {node.Name} arguments count mismatch, arg {argDef.Name} is required");
                            wNode.Args[i] = new CallArg
                            {
                                Source = argNode?.Source,
                                Value = argNode?.Value,
                                ValueType = await context.GetNodeTypeAsync<ValueType>(argDef.Type, token: token).ConfigureAwait(false),
                            };
                        }
                    }

                    workflows.Add(wNode.Name, wNode);

                    // Relations
                    if (node.Previous is { Length: > 0 })
                    {
                        wNode.Previous = new BaseWorkflow[node.Previous.Length];
                        for (int j = 0; j < node.Previous.Length; j++)
                        {
                            if (!workflows.TryGetValue(node.Previous[j], out BaseWorkflow? prevNode))
                                throw new InvalidOperationException($"Previous workflow node {node.Previous[j]} of node {node.Name} is not declared before it");
                            wNode.Previous[j] = prevNode;
                            prevNode.Next ??= [];
                            prevNode.Next = prevNode.Next.Append(wNode).ToArray();
                        }
                    }
                    else
                    {
                        topNodes.Add(wNode);
                    }
                }

                // should have only one entry node
                if (topNodes.Count != 1)
                    throw new InvalidOperationException($"BaseWorkflow schema {Name} should have exactly one entry node, but found {topNodes.Count}");

                _firstNode = topNodes.First();
            }

            var wfContext = ActivatorUtilities.CreateInstance<WorkflowContext>(context.Services);
            wfContext.CopySchemaContextItem(context); // copy context items
            wfContext.Locale = context.Locale;

            // Check args
            IValueAccess[]? initArgs = null;
            if (Args is { Length: > 0})
            {
                initArgs = new IValueAccess[Args.Length];
                for (int i = 0; i < Args.Length; i++)
                {
                    FunctionNodeArgument argDef = Args[i];

                    // Params argument: collect the declared argument and its trailing actual arguments into one
                    // array, the same way FunctionType.CallAsync packs the trailing arguments of a params parameter.
                    if (argDef.Variadic == true)
                    {
                        ArrayType? arrayType = argDef.ValueType as ArrayType
                            ?? await context.GetArrayNodeTypeAsync(argDef.ValueType!, token).ConfigureAwait(false);
                        if (arrayType is null)
                            throw new InvalidOperationException($"The workflow {Name} argument {argDef.Name} has no valid array type");

                        JsonArray items = [];
                        // An actual argument that itself is an array is unpacked into multiple trailing
                        // arguments, the same way FunctionType.CallAsync unpacks the params arguments.
                        foreach (object? item in VariadicArgs.Unpack(args, i, arrayType.Element?.GetCsharpType()))
                        {
                            // The empty actual arguments are ignored, the params packing of
                            // FunctionType.CallAsync treats them the same way.
                            if (item?.ToJsonNode() is { } json && !json.IsEmpty())
                                items.Add(json);
                        }

                        initArgs[i] = arrayType.Create(wfContext, items)
                            ?? throw new InvalidOperationException($"The workflow {Name} can't start with not valid arguments");
                    }
                    else
                        initArgs[i] = argDef.ValueType!.Create(wfContext, args?.ElementAtOrDefault(i));

                    if (!initArgs[i].IsValid)
                        throw new InvalidOperationException($"The workflow {Name} can't start with not valid arguments");
                    initArgs[i].SetPropertyValue<Name, string>(argDef.Name);
                }
            }

            // Restore
            IWorkflowContextPersistence? persistence = context.GetService<IWorkflowContextPersistence>();
            if (persistence != null)
            {
                var result = await persistence.ListAsync(Name, null, WorkflowStatus.Running).ConfigureAwait(false);
                if (token.IsCancellationRequested) return null;
                if (result.Item2 > 0)
                {
                    // only should have one running context
                    var snapshot = result.Item1.OrderBy(s => s.Id).First();
                    wfContext.Initialize(this, _firstNode, null, snapshot, initArgs, logObserver);
                    return wfContext;
                }
            }

            // Init
            wfContext.Initialize(this, _firstNode, null, null, initArgs, logObserver);
            return wfContext;
        }
        catch (Exception ex)
        {
            context.LogError(ex, "The init workflow failed");
            throw;
        }
    }

    /// <summary>
    /// Process the workflow streamly
    /// </summary>
    public async IAsyncEnumerable<WorkflowLog> ProcessWorkflowStreamAsync(SchemaContext context, object?[]? args = null, [EnumeratorCancellation] CancellationToken token = default, Action<WorkflowContext>? onStarted = null)
    {
        Channel<WorkflowLog> channel = Channel.CreateUnbounded<WorkflowLog>();

        try
        {
            WorkflowContext? ctx = null;
            ctx = await ProcessWorkflowAsync(context, args ?? [], log =>
            {
                channel.Writer.TryWrite(log);
                if (log.Step is null)
                    channel.Writer.TryComplete();
            }, token);
            if (ctx is null)
            {
                // the workflow can't be started, report the definition error instead of completing silently
                if (!string.IsNullOrWhiteSpace(Error))
                    channel.Writer.TryWrite(new WorkflowLog(Guid.Empty, null, WorkflowStatus.Error, JsonValue.Create(Error)));

                channel.Writer.TryComplete();
            }
            else
            {
                onStarted?.Invoke(ctx);
            }
        }
        catch (Exception ex)
        {
            channel.Writer.TryComplete(ex);
        }

        await foreach (var log in channel.Reader.ReadAllAsync(token))
            yield return log;
    }

    #endregion
}
