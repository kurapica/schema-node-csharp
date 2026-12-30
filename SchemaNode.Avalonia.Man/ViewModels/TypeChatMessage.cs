using System.Collections.ObjectModel;

namespace SchemaNode.Avalonia.Man.ViewModels;

/// <summary>
/// One message rendered in the type definition assistant transcript. Instances are immutable; the
/// screen appends them to its observable collection.
/// </summary>
public sealed class TypeChatMessage
{
    /// <summary>Creates an assistant transcript entry.</summary>
    public TypeChatMessage(
        string role,
        string text,
        bool isError = false,
        IReadOnlyList<TypeChatWorkflowGroup>? workflows = null)
    {
        Role = role;
        Text = text;
        IsError = isError;
        Workflows = workflows ?? [];
    }

    /// <summary>The transport role, <c>user</c> or <c>assistant</c>.</summary>
    public string Role { get; }

    /// <summary>The message text.</summary>
    public string Text { get; }

    /// <summary>Whether the entry presents a failure rather than a normal answer.</summary>
    public bool IsError { get; }

    /// <summary>True for user messages; used by the view for bubble styling.</summary>
    public bool IsUser => Role == "user";

    /// <summary>
    /// Logs of the workflow tools dispatched for this turn, grouped per workflow call
    /// (counterpart of the workflow blocks in schemaChatPanel.vue).
    /// </summary>
    public IReadOnlyList<TypeChatWorkflowGroup> Workflows { get; }

    /// <summary>Whether the entry carries workflow tool logs.</summary>
    public bool HasWorkflows => Workflows.Count > 0;
}

/// <summary>One workflow tool call with the logs it emitted while running.</summary>
public sealed class TypeChatWorkflowGroup
{
    public TypeChatWorkflowGroup(string workflowId, string tool, string workflow)
    {
        WorkflowId = workflowId;
        Tool = tool;
        Workflow = workflow;
    }

    /// <summary>Identifier of the workflow call; every tool call gets its own.</summary>
    public string WorkflowId { get; }

    /// <summary>The model side tool name used to invoke the workflow.</summary>
    public string Tool { get; }

    /// <summary>The full name of the workflow type.</summary>
    public string Workflow { get; }

    /// <summary>Localized status of the latest log of this call.</summary>
    public string StatusText { get; set; } = string.Empty;

    /// <summary>Logs emitted by this call, in arrival order.</summary>
    public ObservableCollection<TypeChatWorkflowLogEntry> Logs { get; } = new();
}

/// <summary>One log line emitted by a workflow tool.</summary>
public sealed class TypeChatWorkflowLogEntry
{
    public TypeChatWorkflowLogEntry(string step, string statusText, string message, string payload)
    {
        Step = step;
        StatusText = statusText;
        Message = message;
        Payload = payload;
    }

    /// <summary>The step the log belongs to, or the localized workflow level label.</summary>
    public string Step { get; }

    /// <summary>Localized step status.</summary>
    public string StatusText { get; }

    /// <summary>Intermediate message written by the workflow.</summary>
    public string Message { get; }

    /// <summary>Payload carried by the log, formatted as JSON.</summary>
    public string Payload { get; }

    /// <summary>Whether the log carries a message.</summary>
    public bool HasMessage => Message.Length > 0;

    /// <summary>Whether the log carries a payload.</summary>
    public bool HasPayload => Payload.Length > 0;
}
