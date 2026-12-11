namespace SchemaNode.AI.Options;

/// <summary>
/// The chat completion back-end used by the schema assistant.
/// </summary>
public enum SchemaChatProvider
{
    /// <summary>OpenAI hosted API, or any OpenAI compatible server when an endpoint is configured.</summary>
    OpenAI,

    /// <summary>Azure OpenAI Service.</summary>
    AzureOpenAI,

    /// <summary>Local Ollama server through its OpenAI compatible <c>/v1</c> endpoint.</summary>
    Ollama,

    /// <summary>
    /// DeepSeek through its OpenAI compatible API. The default endpoint is
    /// <c>https://api.deepseek.com</c>; <see cref="SchemaChatOptions.Endpoint"/> may override it.
    /// </summary>
    DeepSeek,

    /// <summary>
    /// Deterministic in-process provider used when no model is available. It returns a valid
    /// NodeSchema payload for schema change requests so the editor flow can be exercised.
    /// </summary>
    Mock,
}

/// <summary>
/// Configuration for the schema assistant chat endpoint.
/// Register via <see cref="SchemaNodeChatInjection.AddSchemaChat"/>.
/// </summary>
public class SchemaChatOptions
{
    /// <summary>Default configuration section name in <c>appsettings.json</c>.</summary>
    public const string SectionName = "SchemaChat";

    /// <summary>The chat completion provider.</summary>
    public SchemaChatProvider Provider { get; set; } = SchemaChatProvider.OpenAI;

    /// <summary>The model identifier (or Azure deployment name).</summary>
    public string ModelId { get; set; } = "gpt-4.1-mini";

    /// <summary>
    /// The provider API key. Required by <see cref="SchemaChatProvider.OpenAI"/>,
    /// <see cref="SchemaChatProvider.AzureOpenAI"/> and <see cref="SchemaChatProvider.DeepSeek"/>;
    /// not used by <see cref="SchemaChatProvider.Ollama"/>.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Optional endpoint.
    /// <list type="bullet">
    ///   <item><b>OpenAI</b>: overrides the default <c>https://api.openai.com/v1</c> endpoint.</item>
    ///   <item><b>AzureOpenAI</b>: required resource endpoint.</item>
    ///   <item><b>Ollama</b>: base URL, defaults to <c>http://localhost:11434</c>.</item>
    ///   <item><b>DeepSeek</b>: base URL, defaults to <c>https://api.deepseek.com</c>; <c>/v1</c> is appended when missing.</item>
    /// </list>
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>Azure deployment name. Falls back to <see cref="ModelId"/>.</summary>
    public string? DeploymentName { get; set; }

    /// <summary>Maximum number of previous chat messages sent back to the model.</summary>
    public int MaxHistoryMessages { get; set; } = 20;

    /// <summary>Maximum number of conversations kept in memory.</summary>
    public int MaxConversations { get; set; } = 500;

    /// <summary>Conversation idle timeout in minutes.</summary>
    public int ConversationTimeoutMinutes { get; set; } = 60;

    /// <summary>Maximum number of tool invocation rounds for one user message.</summary>
    public int MaxIterationsPerRequest { get; set; } = 8;

    /// <summary>
    /// Maximum number of times the same workflow may be re-entered through explicit AI node tool
    /// calls in one call chain. An AI node can name its own hosting workflow as a tool to recurse;
    /// this bound stops runaway recursion. Values below 1 are treated as 1.
    /// </summary>
    public int MaxToolRecursionDepth { get; set; } = 10;

    /// <summary>Maximum time in seconds for one assistant turn. Zero disables the timeout.</summary>
    public int RequestTimeoutSeconds { get; set; } = 120;

    /// <summary>Maximum accepted user message length.</summary>
    public int MaxMessageChars { get; set; } = 8000;

    /// <summary>
    /// Maximum number of characters of structured context embedded in the prompt. Larger context is
    /// truncated with an explicit note; the agent can still read the full value with tools.
    /// </summary>
    public int MaxPromptSchemaChars { get; set; } = 40_000;

    /// <summary>The sampling temperature.</summary>
    public float? Temperature { get; set; } = 0.2f;

    /// <summary>The maximum number of output tokens. Null uses the provider default.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Adds <c>reasoning_effort: "none"</c> to Ollama chat completion requests. Ollama maps it to
    /// its native <c>think: false</c> switch; thinking consumes the output budget and can leave
    /// the content empty. Ignored by the other providers.
    /// </summary>
    public bool DisableThinking { get; set; } = true;

    /// <summary>Whether the streaming endpoint is enabled.</summary>
    public bool EnableStreaming { get; set; } = true;

    /// <summary>
    /// Public workflow type names exposed to every conversation as tools. A chat request can add
    /// more workflows; the lists are merged and deduplicated. The built-in introspection tools
    /// (<c>system.schema.introspection.*</c>) are always exposed as well. Every tool runs its
    /// workflow through <c>WorkflowType.ProcessWorkflowAsync</c>; a plain function is wrapped by a
    /// workflow that contains a single call node. The list is empty by default.
    /// </summary>
    public string[] ToolWorkflows { get; set; } = [];
}
