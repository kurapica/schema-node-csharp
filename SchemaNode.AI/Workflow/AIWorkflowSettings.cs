using SchemaNode.Attribute;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.String;
using SchemaNode.Relation;
using SchemaNode.Schema;
using System.Text.Json.Serialization;
using static SchemaNode.AI.Utility.Constant;
using static SchemaNode.Utility.Constant;
using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.AI.Workflow;

/// <summary>
/// References a function or workflow exposed to the model as a callable tool.
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_AI}.tool")]
[Meta<Valid>(NS_SYSTEM_SCHEMA_REFLECT_IS_NODE_KIND, NODE_SELF, false, NODE_KIND_WORKFLOW, NODE_KIND_FUNCTION)]
public class AIToolType : AnyType;

/// <summary>
/// The AI workflow node settings. The class is generated as a struct schema, so the Man
/// workflow editor renders it through the normal <c>State</c> editor without special casing.
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_AI}.settings")]
public sealed class AIWorkflowSettings
{
    /// <summary>
    /// Optional system instruction supplied to the model.
    /// </summary>
    [Meta<SchemaType>(typeof(SchemaNode.Scalar.Prompt))]
    public string? SystemPrompt { get; set; }

    /// <summary>
    /// Optional task instruction appended to the prompt sources.
    /// </summary>
    [Meta<SchemaType>(typeof(SchemaNode.Scalar.Prompt))]
    public string? Instruction { get; set; }

    /// <summary>
    /// The ordered prompt sources. Each source can be literal text, the node's bound context
    /// object, or the payload of an upstream workflow node.
    /// </summary>
    public AIWorkflowPromptSource[]? Prompts { get; set; }

    /// <summary>
    /// The functions and workflows exposed to the model as tools. Each entry is the full type name
    /// of a function or workflow; the runtime validates the node kind when the tool is created.
    /// </summary>
    [Meta<SchemaType>(typeof(AIToolType))]
    public string[]? Tools { get; set; }

    /// <summary>
    /// When enabled, only the tools configured in <see cref="Tools"/> are exposed to the model;
    /// the built-in public tools and the host configured public tools are not loaded. This keeps
    /// the context free of public tools for scenarios that must run with custom tools only.
    /// </summary>
    public bool NoPublicTool { get; set; }
}

/// <summary>
/// The workflow session state for the AI node. It records the last error, which is useful when a
/// workflow is inspected after a failure.
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_AI}.session")]
public sealed class AIWorkflowSession
{
    /// <summary>The last error, null after a successful run.</summary>
    public string? LastError { get; set; }
}

/// <summary>
/// One prompt source. Literal text becomes a labeled block in the instruction; context and
/// payload sources become structured data blocks.
/// </summary>
[Meta<SchemaType>("system.workflow.ai.prompt")]
public sealed class AIWorkflowPromptSource
{
    /// <summary>The kind of the source.</summary>
    [Meta<PrimaryIndex>(0)]
    public AIWorkflowPromptSourceKind Kind { get; set; } = AIWorkflowPromptSourceKind.Text;

    /// <summary>Optional label shown before the block.</summary>
    [Meta<PrimaryIndex>(1)]
    public string? Label { get; set; }

    /// <summary>Literal text for <see cref="AIWorkflowPromptSourceKind.Text"/>.</summary>
    [Meta<SchemaType>(typeof(Scalar.Prompt))]
    [Relation<Visible, Call>(NODE_SELF, NS_SYSTEM_LOGIC_EQ, $"@{nameof(Kind)}", AIWorkflowPromptSourceKind.Text)]
    public string? Text { get; set; }

    /// <summary>
    /// An optional payload access path (for example <c>max</c>) for
    /// <see cref="AIWorkflowPromptSourceKind.Payload"/>.
    /// </summary>
    [Meta<EntrySourceConsumer>(true)]
    [Relation<Visible, Call>(NODE_SELF, NS_SYSTEM_LOGIC_EQ, $"@{nameof(Kind)}", AIWorkflowPromptSourceKind.Payload)]
    public string? Access { get; set; }
}

/// <summary>
/// The kind of an <see cref="AIWorkflowPromptSource"/>.
/// </summary>
[Meta<SchemaType>("system.workflow.ai.promptsource")]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AIWorkflowPromptSourceKind
{
    /// <summary>Literal text.</summary>
    Text,

    /// <summary>The payload of an upstream workflow node, optionally narrowed by a path.</summary>
    Payload,
}
