using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using SchemaNode.AI.Options;
using SchemaNode.AI.Runtime;
using SchemaNode.AI.Utility;
using SchemaNode.Context;
using SchemaNode.Utility;

namespace SchemaNode.AI.Prompt;

/// <summary>
/// Provides the shared public prompt. The prompt text is stored in the <c>locale</c> JSON files
/// and resolved through <see cref="Locale"/> using <see cref="SchemaContext.Locale"/>; the files
/// are copied to the output directory so they can be edited without rebuilding.
/// </summary>
internal static class AIPromptBuilder
{
    /// <summary>The locale key of the shared public prompt.</summary>
    internal const string PublicPromptKey = "ai.prompt";

    private const string DefaultLocale = "enUS";

    /// <summary>
    /// Gets the shared public prompt for the locale of <paramref name="context"/>. Falls back to
    /// English when the context locale has no translation.
    /// </summary>
    public static string BuildPublicPrompt(SchemaContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string locale = NormalizeLocale(context.Locale);
        string? prompt = Locale.GetString(PublicPromptKey, locale)
            ?? (locale == DefaultLocale ? null : Locale.GetString(PublicPromptKey, DefaultLocale));

        return prompt?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Serializes the structured data blocks as one JSON object. Returns null when there is no data.
    /// </summary>
    public static ChatMessage? BuildDataMessage(
        IReadOnlyList<AIChatDataBlock> data,
        SchemaChatOptions options)
    {
        if (data.Count == 0) return null;

        JsonObject root = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (AIChatDataBlock block in data)
        {
            if (string.IsNullOrWhiteSpace(block.Name)) continue;
            string name = block.Name.Trim();
            string unique = name;
            int index = 2;
            while (!names.Add(unique))
                unique = $"{name}_{index++}";
            root[unique] = block.Value?.DeepClone();
        }

        if (root.Count == 0) return null;

        string text = root.ToJsonString(SchemaChatJson.Options);
        if (options.MaxPromptSchemaChars > 0 && text.Length > options.MaxPromptSchemaChars)
        {
            string prefix = text[..options.MaxPromptSchemaChars];
            JsonObject truncated = new()
            {
                ["_truncated"] = true,
                ["_originalChars"] = text.Length,
                ["_jsonPrefix"] = prefix,
            };
            text = truncated.ToJsonString(SchemaChatJson.Options);
        }

        return new ChatMessage(ChatRole.User, text);
    }

    /// <summary>
    /// Normalizes a context locale ("zh-CN", "zh_CN", "zh" → "zhCN"; "en-US", "en" → "enUS")
    /// to the locale codes used by the locale JSON files.
    /// </summary>
    private static string NormalizeLocale(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale)) return DefaultLocale;

        string compact = locale.Replace("-", string.Empty).Replace("_", string.Empty).Trim();
        if (compact.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zhCN";
        if (compact.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return DefaultLocale;
        return compact;
    }
}
