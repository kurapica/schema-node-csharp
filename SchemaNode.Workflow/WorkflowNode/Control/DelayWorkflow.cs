using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Workflow;
using static SchemaNode.Utility.WorkflowConstant;
// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode.Control;

[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.delay")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class DelayWorkflow: BaseWorkflow
{
    public Task ProcessAsync(WorkflowContext context, long duration)
    {
        Task.Run(async () =>
        {
            try
            {
                if (duration > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(duration)).ConfigureAwait(false);
                context.Done(this);
            }
            catch (InvalidOperationException)
            {
                // the workflow context was terminated while waiting, nothing left to continue
            }
        });
        return Task.CompletedTask;
    }
}
