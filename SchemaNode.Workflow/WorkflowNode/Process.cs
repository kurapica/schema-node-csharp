using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Schema;
using SchemaNode.Utility;
using SchemaNode.Function;
using SchemaNode.Property.Common;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;
using SchemaType = SchemaNode.Property.Core.SchemaType;
using SchemaNode.Workflow;
namespace SchemaNode.WorkflowNode;

/// <summary>
/// Process another workflow
/// </summary>
[Meta<Property.Workflow.WorkflowKind>(WORKFLOW_KIND_PROCESS)]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW}.process")]
public class Process<T>: BaseWorkflow,
    IWorkflowPayload<T>
{
    private Runtime.WorkflowType? _workflow;
    private CallArg[]? _args;

    public override async Task LoadAsync(SchemaContext context, WorkflowStepSchema schema, CancellationToken token = default)
    {
        var process = schema.GetProperty<ProcessProperty>()?.Value;
        if (process == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_PROCESS_NOT_VALID;
            return;
        }
        _workflow = await context.GetNodeTypeAsync<Runtime.WorkflowType>(process.Workflow, token: token).ConfigureAwait(false);
        if (_workflow == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_PROCESS_NOT_VALID;
            return;
        }
        _args = process.Args;
    }

    /// <summary>
    /// Process the func process
    /// </summary>
    public async Task ProcessAsync(WorkflowContext context)
    {
        if (_workflow is null)
        {
            context.Error(this, "The process workflow is not defined.");
            return;
        }

        try
        {
            await foreach(var log in _workflow.ProcessWorkflowStreamAsync(context, _args?.Select<CallArg, object?>(callArg => string.IsNullOrEmpty(callArg.Source)
                    ? callArg.Value?.DeepClone()
                    : context.GetWorkflowPayload(callArg.Source)).ToArray() ?? []).ConfigureAwait(false))
            {
                if (log.Step is null)
                {
                    SetPayload(context, log.Payload);
                    break;
                }
                else
                    context.LogWorkflow(log.Step, log.Message);
            }
        }
        catch (Exception e)
        {
            context.Error(this, e.GetInnermostException().Message);
        }
    }
}

[Meta<ForSchema>(SCHEMA_KIND_NODE_WORKFLOW_STEP)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP}.workflow.process")]
[Relation<Visible, Relation.Call>("process", $"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW_NODE}.{nameof(SystemReflectWorkflowNode.iskind)}", $"@{nameof(WorkflowStepSchema.Type)}", WORKFLOW_KIND_PROCESS)]
[Relation<Default, Relation.Call>($"process.{nameof(WorkflowCall.Payload)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WorkflowStepSchema.Payload)}")]
public class ProcessProperty : WorkflowCallProperty;