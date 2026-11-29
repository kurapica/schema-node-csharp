using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SchemaNode.Workflow;

/// <summary>
/// The workflow step log data
/// </summary>
public sealed record WorkflowLog(Guid ID, BaseWorkflow? Step, WorkflowStatus Status, JsonNode? Message = null, object? Payload = null, WorkflowLog? Inner = null);