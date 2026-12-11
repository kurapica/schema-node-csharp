using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Node;
using SchemaNode.Property.Core;
using SchemaNode.Property.String;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Workflow;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.WorkflowNode.Control;

/// <summary>
/// Iterate the array and provide each item with order
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.iterator")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class IteratorWorkflow<T> : BaseWorkflow, IWorkflowSession<int?>, IWorkflowPayload<T>
{
    public async Task<int?> ProcessAsync(WorkflowContext context, int? index,
        [Meta<EntrySourceConsumer>(true)]
        [Meta<AccessEntryConsumer>]
        [Relation<AccessEntryConsumer, Assign>(NODE_SELF, $"{NS_SYSTEM_SCHEMA_REFLECT_ARRAY}.{nameof(Function.Reflect.Array.iselementsassignableto)}", NODE_SELF, $"@{NODE_PAYLOAD}")]
        string access)
    {
        index ??= 0;
        var payload = context.GetWorkflowPayload(access);
        if (payload is IEnumerable<IValueAccess> array)
        {
            IValueAccess? item = array is ArrayNode node ? node[index.Value] as IValueAccess : array.Skip(index.Value).FirstOrDefault();
            if (item is not null)
            {
                SetPayload(context, item);
                return ++index;
            }
        }
        SetPayload(context, null);
        return index;
    }


    public Task ReleaseSessionAsync(WorkflowContext context, int? session) => Task.CompletedTask;
}
