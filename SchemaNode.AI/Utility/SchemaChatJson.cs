using System.Text.Json;
using System.Text.Json.Nodes;
using SchemaNode.Runtime;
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

    /// <summary>
    /// Converts a runtime value, a <see cref="JsonNode"/> or an <see cref="IValueAccess"/> into a
    /// detached JSON node. Unknown shapes fall back to the configured serializer.
    /// </summary>
    public static JsonNode? ToJsonNode(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonNode node:
                return node.DeepClone();
            case JsonElement element:
                return element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                    ? null
                    : JsonNode.Parse(element.GetRawText());
            case IValueAccess access:
                try
                {
                    return ToJsonNode(access.GetValue<object>());
                }
                catch
                {
                    return null;
                }
            default:
                return JsonSerializer.SerializeToNode(value, Options);
        }
    }
}
