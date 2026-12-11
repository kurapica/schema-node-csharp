﻿﻿﻿﻿using Microsoft.Extensions.Logging;
using SchemaNode.Context;
using SchemaNode.Http;
using SchemaNode.Property.App;
using SchemaNode.Runtime;
using SchemaNode.Utility;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;

namespace SchemaNode.Api.Schema.Info;

/// <summary>
/// The workflow process api
/// </summary>
public class ProcessWorkflowApi : SchemaApi<ProcessWorkflowRequest, ProcessWorkflowResponse>
{
    /// <inheritdoc />
    protected override async Task<ProcessWorkflowResponse?> ExecuteAsync(ProcessWorkflowRequest request,
        CancellationToken cancellationToken)
    {
        Logger.LogDebug("[Api]ProcessWorkflow [Request]{request}", request);

        // get workflow node
        NodeType? node = await SchemaContext.GetNodeTypeAsync(request.Name, token: cancellationToken).ConfigureAwait(false);
        if (node is not Runtime.WorkflowType workflow || workflow.IsForkable) return new ProcessWorkflowResponse { Result = null };

        // set target
        if (!string.IsNullOrWhiteSpace(request.App) || !string.IsNullOrWhiteSpace(request.Target))
            SchemaContext.SetAccess(request.App, request.Target);

        // authorize
        await SchemaContext.AuthorizeAsync(node, PolicyScope.FuncExecute, token: cancellationToken).ConfigureAwait(false);

        // Process workflow
        await foreach (var log in workflow.ProcessWorkflowStreamAsync(SchemaContext, request.Args?.Select(object? (p) => p).ToArray()).ConfigureAwait(false))
        {
            if (log.Step is null)
            {
                // the payload may be empty, the node error (if any) is carried by the terminal log message
                if (log.Message is not null)
                    Logger.LogError("[Api]ProcessWorkflow [{name}] ended with an error [{message}]", request.Name, log.Message.ToJsonString());

                return new ProcessWorkflowResponse { Result = log.Payload?.ToJsonNode() };
            }
        }

        return new ProcessWorkflowResponse
        {
            Result = null
        };
    }
}

/// <summary>
/// The workflow process request
/// </summary>
public class ProcessWorkflowRequest : SchemaApiRequest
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

/// <summary>
/// The workflow process response
/// </summary>
public class ProcessWorkflowResponse : SchemaApiResponse
{
    /// <summary>
    /// The result
    /// </summary>
    public JsonNode? Result { get; set; }
}