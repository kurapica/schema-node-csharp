using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Runtime;

namespace SchemaNode.Node;

/// <summary>
/// The workflow call node, used to apply the relations from the called workflow argument
/// </summary>
public class WorkflowCallNode : StructNode
{
    /// <summary>
    /// The workflow field
    /// </summary>
    public StringNode? WorkflowField { get; }

    /// <summary>
    /// The arguments field
    /// </summary>
    public WorkflowCallArgsNode? ArgsField { get; }

    public WorkflowCallNode(ISchemaContext? context, IValueTypeAccess type, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders)
        : base(context, type as StructType ?? throw new InvalidCastException($"The type '{type.Name}' is not a valid function call type."), value, parent, propertyProviders)
    {
        WorkflowField = GetAccessValue(nameof(WorkflowCall.Workflow)) as StringNode;
        ArgsField = GetAccessValue(nameof(WorkflowCall.Args)) as WorkflowCallArgsNode;

        if (!FullMode) return;

        if (WorkflowField is not null)
            RecordSubscription(WorkflowField.Subscribe(_item => { _ = RefreshArgsAsync(); }, true), this);
    }

    /// <summary>
    /// Refresh the function call arguments
    /// </summary>
    private async Task RefreshArgsAsync()
    {
        if (!FullMode || Context is not SchemaContext ctx) return;

        string? func = WorkflowField?.GetValue<string>();
        WorkflowType? workflowType = !string.IsNullOrWhiteSpace(func) ? await ctx.GetNodeTypeAsync<WorkflowType>(func).ConfigureAwait(false) : null;
        ArgsField?.RefreshWorkflowCall(workflowType);
    }
}
