using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;
// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode.Control;

[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.exit")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class ExitWorkflow: BaseWorkflow
{
    public async Task ProcessAsync(WorkflowContext context, bool cond, bool meet = true)
    {
        if (cond == meet)
        {
            await context.TerminateAsync().ConfigureAwait(false);
        }
        else
        {
            context.Done(this);
        }
    }
}