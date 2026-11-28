using SchemaNode.Attribute;
using SchemaNode.Function;
using SchemaNode.Node;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Struct;
using SchemaNode.Relation;
using SchemaNode.Schema;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.Property;

public abstract class WorkflowCallProperty : Property<WorkflowCall>, ITypeRefProperty
{
    /// <inheritdoc/>
    public IEnumerable<string> GetRefTypes()
    {
        if (Value?.Workflow is not null)
            yield return Value.Workflow;
    }
}

[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_WORKFLOW}.call")]
[Meta<DataNodeType>(typeof(WorkflowCallNode))]
public class WorkflowCall
{
    /// <summary>
    /// The payload type
    /// </summary>
    [Meta<SchemaType>(typeof(Schema.ValueType))]
    [Meta<DisplayOnly>(true)]
    [Meta<InVisible>(true)]
    public string Payload { get; set; } = string.Empty;

    /// <summary>
    /// The call function
    /// </summary>
    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_WORKFLOW}.type")]
    [Meta<Valid>($"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW}.{nameof(SystemReflectWorkflow.notforkable)}", NODE_SELF)]
    [Relation<Valid, Assign>(nameof(Workflow), $"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW}.{nameof(SystemReflectWorkflow.withpayload)}", $"@{nameof(Workflow)}", $"@{nameof(Payload)}")]
    public string Workflow { get; set; } = string.Empty;

    /// <summary>
    /// The argument list
    /// </summary>
    [Relation<Visible, Call>(nameof(Args), $"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW}.{nameof(SystemReflectWorkflow.hasargs)}", $"@{nameof(Workflow)}")]
    [Meta<DataNodeType>(typeof(WorkflowCallArgsNode))]
    public CallArg[] Args { get; set; } = [];
}