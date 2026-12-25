using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Generator;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Property.Struct;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;
using NodeKind = SchemaNode.Property.Record.NodeKind;
using NodeType = SchemaNode.Property.Core.NodeType;
using RuntimeWorkflowNodeType = SchemaNode.Runtime.WorkflowNodeType;
using SchemaKind = SchemaNode.Property.Record.SchemaKind;
using SchemaType = SchemaNode.Property.Core.SchemaType;

namespace SchemaNode.Schema;

/// <summary>
/// The workflow node schema
/// </summary>
[Meta<SchemaKind>(SCHEMA_KIND_NODE_WORKFLOW_NODE, SCHEMA_KIND_ORDER_WORKFLOW_NODE)]
[Meta<NodeKind>(NODE_KIND_WORKFLOW_NODE, SCHEMA_KIND_ORDER_WORKFLOW_NODE)]
[Meta<NodeType>(typeof(RuntimeWorkflowNodeType))]
[Meta<SchemaGenerator>(typeof(WorkflowNodeGenerator))]
[Meta<Append>(typeof(Generics), typeof(Relations))]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_WORKFLOW}.node.schema")]
[Meta<Attach>(SCHEMA_KIND_NODE_WORKFLOW_NODE)]
public sealed class WorkflowNodeSchema: PropertyOwner
{
    /// <summary>
    /// The workflow kind
    /// </summary>
    [Meta<SchemaType>(typeof(Enum.Workflow.WorkflowKind))]
    public string Kind { get; set; } = null!;

    /// <summary>
    /// The workflow result type
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string? Payload { get; set; }
    
    /// <summary>
    /// The state schema type for creation
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string? Settings { get; set; }
    
    /// <summary>
    /// The session schema type for processing
    /// </summary>
    [Meta<SchemaType>(typeof(ValueType))]
    public string? Session { get; set; }

    /// <summary>
    /// The workflow arguments
    /// </summary>
    [Meta<VariadicEnable>(true)]
    public FuncArg[]? Args { get; set; } = [];
}

/// <summary>
/// Declare workflow property for node schema
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_WORKFLOW}.node.workflownode")]
[Meta<ReadOnly>(true)] // only system workflow schema allowed
[Meta<NoInherit>(true)]
[Relation<Visible, Relation.Call>("workflowNode", NS_SYSTEM_LOGIC_EQ, $"@{nameof(NodeSchema.Kind)}", NODE_KIND_WORKFLOW_NODE)]
public sealed class WorkflowNodeProperty: Property<WorkflowNodeSchema>
{
    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        if (!HasValue) return null;
        var intro = Value!.ToIntrospection(context, SCHEMA_KIND_NODE_WORKFLOW_NODE) as WorkflowNodeSchema;
        intro!.Args = intro.Args?.Select(p => p.ToIntrospection(context, SCHEMA_KIND_NODE_FUNC_ARG) as FuncArg ?? p).ToArray();
        return intro.ToJsonNode();
    }
}

/// <summary>
/// Represents the workflow node type
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_WORKFLOW}.node.type")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_WORKFLOW_NODE)]
public class WorkflowNodeType: AnyType;
