using Microsoft.Extensions.Logging;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Http;
using SchemaNode.Property.App;
using SchemaNode.Runtime;
using SchemaNode.Utility;
using SchemaNode.Workflow;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace SchemaNode.Api.Schema.Info;

/// <summary>
/// The workflow process api
/// </summary>
[Stream]
public class ProcessWorkflowStreamApi : SchemaApi<ProcessWorkflowStreamRequest, ProcessWorkflowResponse>
{
    /// <inheritdoc />
    protected override async IAsyncEnumerable<string> ExecuteStreamAsync(ProcessWorkflowStreamRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Logger.LogDebug("[Api]ProcessWorkflow [Request]{request}", request);

        // get workflow node
        NodeType? node = await SchemaContext.GetNodeTypeAsync(request.Name, token: cancellationToken).ConfigureAwait(false);
        if (node is not Runtime.WorkflowType workflow || workflow.IsForkable) yield break;

        // set target
        if (!string.IsNullOrWhiteSpace(request.App) || !string.IsNullOrWhiteSpace(request.Target))
            SchemaContext.SetAccess(request.App, request.Target);

        // authorize
        await SchemaContext.AuthorizeAsync(node, PolicyScope.FuncExecute, token: cancellationToken).ConfigureAwait(false);

        // Process workflow
        await foreach (var log in workflow.ProcessWorkflowStreamAsync(SchemaContext, request.Args?.Select(object? (p) => p).ToArray()).ConfigureAwait(false))
        {
            var update = new ProcessWorkflowUpdate(log.ID, GetStepName(log), log.Status, log.Message, log.Payload is IValueAccess access ? access.GetValue<object>() : log.Payload);
            yield return update.ToJson() + "\n";
        }
    }

    string? GetStepName(WorkflowLog log)
    {
        if (log.Inner != null && log.Step != null)
        {
            return $"{log.Step.Name}.{GetStepName(log.Inner)}";
        }
        else
            return log.Step?.Name;
    }
}

/// <summary>
/// The workflow process request
/// </summary>
public class ProcessWorkflowStreamRequest : SchemaApiRequest
{
    /// <summary>
    /// The workflow schema name
    /// </summary>
    [Required]
    public required string Name { get; set; }

    /// <summary>
    /// The arguments
    /// </summary>
    [Required]
    public JsonArray Args { get; set; } = [];

    /// <summary>
    /// The application
    /// </summary>
    public string? App { get; set; }

    /// <summary>
    /// The related target
    /// </summary>
    public string? Target { get; set; }
}

public sealed record ProcessWorkflowUpdate(Guid ID, string? Step, WorkflowStatus Status, JsonNode? Message = null, object? Payload = null);