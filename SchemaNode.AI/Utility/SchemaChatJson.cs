using System.Text.Json;
using SchemaNode.Schema;

namespace SchemaNode.AI.Utility;

/// <summary>
/// JSON helpers shared by the chat service, the runtime and the streaming endpoint.
/// </summary>
internal static class SchemaChatJson
{
    /// <summary>
    /// Options used for prompt rendering, SSE payloads and tool results. The options come from the
    /// schema API so schema extension properties are serialized correctly when a workflow returns one.
    /// </summary>
    public static readonly JsonSerializerOptions Options = SchemaNodeJsonExtension.GetSerializerOptions();
}
