using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Utility;
using SchemaNode.Function;
using SchemaNode.Property.Common;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;
using SchemaType = SchemaNode.Property.Core.SchemaType;
using SchemaNode.Workflow;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode;

[Meta<Property.Workflow.WorkflowKind>(WORKFLOW_KIND_CALL)]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW}.call")]
public class Call<T>: BaseWorkflow,
    IWorkflowPayload<T>
{
    private FunctionType? _function;
    private CallArg[]? _args;
    private Enum.ApplyMode? _applyMode = null;

    public override async Task LoadAsync(SchemaContext context, WorkflowStepSchema schema, CancellationToken token = default)
    {
        FuncCall? call = schema.GetProperty<CallProperty>()?.Value;
        if (call == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_CALL_FUNC_NOT_VALID;
            return;
        }
        _function = await context.GetNodeTypeAsync<FunctionType>(call.Func, token: token).ConfigureAwait(false);
        if (_function == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_CALL_FUNC_NOT_VALID;
            return;
        }
        _args = call.Args;
        _applyMode = call.Mode;
    }

    /// <summary>
    /// Process the func call
    /// </summary>
    public async Task ProcessAsync(WorkflowContext context)
    {
        if (_function is null)
        {
            context.Error(this, "The function is not defined.");    
            return;
        }
    
        try
        {
            var args = _args?.Select<CallArg, object?>(callArg => string.IsNullOrEmpty(callArg.Source)
                ? callArg.Value?.DeepClone()
                : context.GetWorkflowPayload(callArg.Source)).ToArray() ?? [];
            var result = await _function.CallAsync<object>(context, args, PayloadType?.Name, _applyMode ?? Enum.ApplyMode.Call).ConfigureAwait(false);
            SetPayload(context, result);
        }
        catch (Exception e)
        {
            context.Error(this, e.GetInnermostException().Message);
        }
    }
}

[Meta<ForSchema>(SCHEMA_KIND_NODE_WORKFLOW_STEP)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP}.workflow.call")]
[Meta<PropertyValueType>($"{NS_SYSTEM_SCHEMA_FUNC_CALL}<{NS_SYSTEM_SCHEMA_FUNC}.type>")]
[Relation<Visible, Relation.Call>("call", $"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW_NODE}.{nameof(SystemReflectWorkflowNode.iskind)}", $"@{nameof(WorkflowStepSchema.Type)}", WORKFLOW_KIND_CALL)]
[Relation<Default, Relation.Call>($"call.{nameof(FuncCall.Return)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WorkflowStepSchema.Payload)}")]
public class CallProperty : FuncCallProperty;