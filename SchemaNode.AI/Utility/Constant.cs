using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.AI.Utility;

public static class Constant
{
    public const string AI_CHAT_FEATURE = "ai_chat";

    public const string WORKFLOW_KIND_AI = "ai";

    public const string NS_SYSTEM_WORKFLOW_AI = $"{NS_SYSTEM_WORKFLOW}.ai";

    /// <summary>
    /// The AI workflow node type. Kept out of <see cref="NS_SYSTEM_WORKFLOW_AI"/> so it does not
    /// shadow the settings and session schemas that live under that namespace.
    /// </summary>
    public const string NS_SYSTEM_WORKFLOW_AI_GENERATE = $"{NS_SYSTEM_WORKFLOW}.aigenerate";
}
