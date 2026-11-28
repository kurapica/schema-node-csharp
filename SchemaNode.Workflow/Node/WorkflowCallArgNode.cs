using SchemaNode.Context;
using SchemaNode.Runtime;
using SchemaNode.Schema;

namespace SchemaNode.Node;

/// <summary>
/// The workflow call argument node, the value field carries the argument properties
/// </summary>
public class WorkflowCallArgNode : StructNode
{
    public WorkflowCallArgNode(ISchemaContext? context, IValueTypeAccess type, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders)
        : base(context, type as Runtime.StructType ?? throw new InvalidCastException($"The type '{type.Name}' is not a valid function call argument type."), value, parent, propertyProviders)
    {
        // forward the function argument properties to the value field
        if (GetAccessValue(nameof(CallArg.Value)) is DataNode valueNode)
            valueNode.AddPropertyProvider(propertyProviders.OfType<FunctionNodeArgument>().FirstOrDefault());
    }
}
