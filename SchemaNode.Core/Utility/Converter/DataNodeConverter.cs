using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SchemaNode.Node;

namespace SchemaNode.Utility;

/// <summary>
/// Serializes a <see cref="DataNode"/> as the JSON value it holds instead of as its runtime
/// structure.
/// </summary>
/// <remarks>
/// A node exposes runtime members that are not serializable (for example
/// <see cref="DataNode.CsharpType"/> of type <see cref="Type"/>). When a node is nested in an
/// <see cref="object"/>-typed member such as a workflow payload or an API response, System.Text.Json
/// used to serialize the node structurally and fail on that member. This converter makes every
/// <see cref="DataNode"/> write the same JSON value as <c>GetValue&lt;JsonNode&gt;()</c>, so call
/// sites no longer need to unwrap nodes before serialization.
/// </remarks>
internal sealed class DataNodeConverter : JsonConverter<DataNode>
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert) => typeof(DataNode).IsAssignableFrom(typeToConvert);

    /// <inheritdoc />
    public override DataNode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException($"Deserializing {typeToConvert.Name} from JSON is not supported.");

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DataNode value, JsonSerializerOptions options)
    {
        // Render the value the node represents (scalar, object or array) instead of its members.
        if (value.TryGetValue(typeof(JsonNode), out object? raw) && raw is JsonNode node)
            node.WriteTo(writer, options);
        else
            writer.WriteNullValue();
    }
}
