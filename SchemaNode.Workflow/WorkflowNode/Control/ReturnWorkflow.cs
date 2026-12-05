using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode.Control;

/// <summary>
/// Set the workflow return value and terminate the workflow
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.return")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class ReturnWorkflow<T>: BaseWorkflow, IWorkflowPayload<T>, IWorkflowReturn
{
    public async Task ProcessAsync(WorkflowContext context, T payload)
    {
        // the workflow executor terminates the workflow as soon as a return node is done
        SetPayload(context, payload);
        await context.TerminateAsync().ConfigureAwait(false);
    }
}
