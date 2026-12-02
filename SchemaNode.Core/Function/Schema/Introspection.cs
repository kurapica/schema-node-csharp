using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Schema;
using SchemaNode.Utility;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Function;

/// <summary>
/// The introspection apis for AI to read all runtime informations as prompt
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}")]
public static class Introspection
{
    /// <summary>
    /// Gets the entry prototype kinds, also the main prototype kind like `node` for all node types
    /// </summary>
    public static async Task<List<KindInfo>> getentrykinds(SchemaContext context)
    {
        List<KindInfo> kinds = [];

        foreach(var entryKind in context.Runtime.GetSchemaKinds().Where(p => p.schemaType.GetMetaProperty<EntryMeta>() is { HasValue: true }))
        {
            kinds.Add(new KindInfo(entryKind.kind, 
                entryKind.schemaType.GetMetaProperty<EntryMeta>()!.Value!.GetSchemaType()!, 
                Locale.GetString($"{entryKind.kind}", context.Locale),
                Locale.GetString($"{entryKind.kind}.{nameof(Description)}", context.Locale)
            ));
        }
        return kinds;
    }

    #region Inner type

    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(PropertyInfo)}")]
    public sealed record PropertyInfo(string Name, string Type, string? Display = null, string? Description = null);

    /// <summary>
    /// The prototype type kind info
    /// </summary>
    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(KindInfo)}")]
    public sealed record KindInfo(string Name, string Meta, string? Display = null, string? Description = null);

    #endregion
}
