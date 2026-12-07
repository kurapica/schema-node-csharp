using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;
// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode.Control;

/// <summary>
/// Break Branch BaseWorkflow
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.break")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class BreakWorkflow: BaseWorkflow
{
    public Task ProcessAsync(WorkflowContext context, bool cond, bool meet = true)
    {
        if (cond == meet)
        {
            context.Terminate(this);
        }
        else
        {
            context.Done(this);
        }
        return Task.CompletedTask;
    }
}