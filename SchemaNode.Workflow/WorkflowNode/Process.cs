using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Schema;
using SchemaNode.Utility;
using SchemaNode.Function;
using SchemaNode.Property.Common;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;
using SchemaType = SchemaNode.Property.Core.SchemaType;
using SchemaNode.Workflow;
namespace SchemaNode.WorkflowNode;

/// <summary>
/// Process another workflow
/// </summary>
[Meta<Property.Workflow.WorkflowKind>(WORKFLOW_KIND_PROCESS)]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW}.process")]
public class Process<T>: BaseWorkflow,
    IWorkflowPayload<T>
{
    private Runtime.WorkflowType? _workflow;
    private CallArg[]? _args;

    public override async Task LoadAsync(SchemaContext context, WorkflowStepSchema schema, CancellationToken token = default)
    {
        var process = schema.GetProperty<ProcessProperty>()?.Value;
        if (process == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_PROCESS_NOT_VALID;
            return;
        }
        _workflow = await context.GetNodeTypeAsync<Runtime.WorkflowType>(process.Workflow, token: token).ConfigureAwait(false);
        if (_workflow == null)
        {
            schema.Error ??= WorkflowErrorCodes.WORKFLOW_PROCESS_NOT_VALID;
            return;
        }
        _args = process.Args;
    }

    /// <summary>
    /// Process the func process
    /// The wait is moved to a background task, so the scheduler worker is released while the sub workflow runs
    /// </summary>
    public Task ProcessAsync(WorkflowContext context)
    {
        if (_workflow is null)
        {
            context.Error(this, "The process workflow is not defined.");
            return Task.CompletedTask;
        }

        object?[] args = _args?.Select<CallArg, object?>(callArg => string.IsNullOrEmpty(callArg.Source)
            ? callArg.Value?.DeepClone()
            : context.GetWorkflowPayload(callArg.Source)).ToArray() ?? [];
        CancellationToken token = context.CancellationToken;

        _ = Task.Run(async () =>
        {
            WorkflowContext? child = null;
            bool terminal = false;

            try
            {
                await foreach (var log in _workflow.ProcessWorkflowStreamAsync(context, args, token, ctx => child = ctx).ConfigureAwait(false))
                {
                    if (log.Step is null)
                    {
                        terminal = true;

                        // the parent context may be terminated while the child is still running
                        if (token.IsCancellationRequested || !context.IsWorkflowRunning(this)) return;

                        if (log.Message is { } message && !string.IsNullOrWhiteSpace(message.ToString()))
                        {
                            // the child workflow terminates with an error
                            context.Error(this, message.ToString());
                        }
                        else
                        {
                            SetPayload(context, log.Payload);
                        }
                        return;
                    }

                    if (!token.IsCancellationRequested)
                        context.LogWorkflow(this, inner: log);
                }

                // the child stream ended without a terminal log, complete the node explicitly
                if (!token.IsCancellationRequested && context.IsWorkflowRunning(this))
                {
                    context.Error(this, "The sub workflow finished without a result.");
                }
            }
            catch (OperationCanceledException)
            {
                // the parent context is terminating
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested && context.IsWorkflowRunning(this))
                {
                    context.Error(this, e.GetInnermostException().Message);
                }
            }
            finally
            {
                // stop the child workflow when the parent context was terminated before it finished
                if (!terminal && child is { } running)
                    running.TerminateBackground();
            }
        });

        return Task.CompletedTask;
    }
}

[Meta<ForSchema>(SCHEMA_KIND_NODE_WORKFLOW_STEP)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP}.workflow.process")]
[Relation<Visible, Relation.Call>("process", $"{NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW_NODE}.{nameof(SystemReflectWorkflowNode.iskind)}", $"@{nameof(WorkflowStepSchema.Type)}", WORKFLOW_KIND_PROCESS)]
[Relation<Default, Relation.Call>($"process.{nameof(WorkflowCall.Payload)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", $"@{nameof(WorkflowStepSchema.Payload)}")]
public class ProcessProperty : WorkflowCallProperty;