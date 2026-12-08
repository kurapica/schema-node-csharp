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
/// Collect item to array when processed
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.collect")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
public class CollectWorkflow<T> : BaseWorkflow, IWorkflowSession<ArrayNode>, IWorkflowPayload<T>
{
    public async Task<ArrayNode?> ProcessAsync(WorkflowContext context, ArrayNode? session,
        [Meta<EntrySourceConsumer>(true)]
        [Meta<AccessEntryConsumer>]
        [Relation<AccessEntryConsumer, Assign>(NODE_SELF, $"{NS_SYSTEM_SCHEMA_REFLECT_ARRAY}.{nameof(Function.Reflect.Array.isassignabletoelement)}", NODE_SELF, $"@{NODE_PAYLOAD}")]
        string access)
    {
        if (PayloadType is null)
        {
            context.Error(this, "The payload type is missing.");
            return null;
        }

        var payload = context.GetWorkflowPayload(access);
        session ??= (PayloadType.Create(context) as ArrayNode)!;
        if (payload is not null)
        {
            if (payload is IEnumerable<IValueAccess> enums)
                foreach(var p in enums)
                    session.Add(p);
            else if (!payload.IsEmpty)
                session.Add(payload);
        }
        SetPayload(context, session);
        return session;
    }


    public Task ReleaseSessionAsync(WorkflowContext context, ArrayNode? session) => Task.CompletedTask;
}
