using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Workflow;
using SchemaNode.Property.Core;
using static SchemaNode.Utility.WorkflowConstant;
using SchemaNode.Schema;

namespace SchemaNode.Function;


[Meta<SchemaType>(NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW_NODE)]
public static class SystemReflectWorkflowNode
{
    /// <summary>
    /// Checks the given workflownode is of the given kind
    /// </summary>
    public static async Task<bool> iskind(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string? workflownode,
        [Meta<SchemaType>(typeof(Enum.Workflow.WorkflowKind))] string kind)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return kind.Equals(workflowType?.WorkflowKind, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The workflownode type has arguments
    /// </summary>
    public static async Task<bool> hasargs(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string workflownode)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return workflowType?.Args?.Length > 0;
    }

    /// <summary>
    /// The workflownode type has state
    /// </summary>
    public static async Task<bool> hasstate(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string workflownode)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return workflowType?.State != null;
    }

    /// <summary>
    /// The workflownode type is forkable
    /// </summary>
    public static async Task<bool> isforkable(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string workflownode)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return workflowType?.GetProperty<Forkable>()?.GetValue<bool>() ?? false;
    }

    /// <summary>
    /// The payload type of the workflow node is assiable to
    /// </summary>
    public static async Task<bool> isassignableto(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string workflownode,
        [Meta<SchemaType>(typeof(Schema.ValueType))] string? type)
    {
        var valueType = !string.IsNullOrWhiteSpace(type) ? await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false) : null;
        if (valueType is null) return true;
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return workflowType?.Payload is { } payloadType && payloadType.IsAssignableTo(valueType);
    }

    /// <summary>
    /// Gets the workflownode payload type
    /// </summary>
    public static async Task<string?> getpayloadtype(SchemaContext context,
        [Meta<SchemaType>(typeof(WorkflowNodeType))] string workflownode)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflownode) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflownode).ConfigureAwait(false) : null;
        return workflowType?.Payload?.Name;
    }

    /// <summary>
    /// Gets the workflownode state type
    /// </summary>
    public static async Task<string?> getstatetype(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowNodeType))] string workflow)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflow) ? await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(workflow).ConfigureAwait(false) : null;
        return workflowType?.State?.Name;
    }
}