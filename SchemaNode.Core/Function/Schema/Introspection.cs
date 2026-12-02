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

    /// <summary>
    /// Gets the prototype kind information
    /// </summary>
    public static async Task<KindInfo?> getkindinfo(SchemaContext context, string kind)
    {
        var schemaKind = context.Runtime.GetSchemaKinds().FirstOrDefault(p => p.kind == kind);
        if (schemaKind.kind is null) return null;

        return new KindInfo(schemaKind.kind,
            schemaKind.schemaType.GetMetaProperty<EntryMeta>()?.Value?.GetSchemaType(),
            Locale.GetString($"{schemaKind.kind}", context.Locale),
            Locale.GetString($"{schemaKind.kind}.{nameof(Description)}", context.Locale)
        );
    }

    /// <summary>
    /// Gets the properties of the given prototype kind
    /// </summary>
    public static async Task<List<PropertyInfo>> getkindproperties(SchemaContext context, string kind)
    {
        var schemaKind = context.Runtime.GetSchemaKinds().FirstOrDefault(p => p.kind == kind);
        if (schemaKind.kind is null) return [];
        List<PropertyInfo> properties = [];
        foreach(var property in context.Runtime.GetSchemaKindPropertyTypes(schemaKind.kind))
        {
            if (property.GetSchemaType() is not { } typeName) continue;
            var propType = await context.GetNodeTypeAsync<Runtime.PropertyType>(typeName).ConfigureAwait(false);
            if (propType is null) continue;
            properties.Add(new PropertyInfo(
                propType.Property, 
                propType.Name,
                propType.ValueType?.Name,
                propType.GetProperty<Display>()?.Value?.ToString(context), 
                propType.GetProperty<Description>()?.Value?.ToString(context)));
        }
        return properties;
    }

    /// <summary>
    /// Gets the node schema of the give semantic type
    /// </summary>
    public static async Task<NodeSchema?> getschema(SchemaContext context, string type, bool full = false)
    {
        var schemaType = !string.IsNullOrWhiteSpace(type) ? await context.GetNodeTypeAsync(type).ConfigureAwait(false) : null;
        if (schemaType is null) return null;
        return full ? schemaType.GetNodeSchema() : schemaType.SchemaRef?.ToIntrospection(context) as NodeSchema;
    }

    #region Inner type

    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(PropertyInfo)}")]
    public sealed record PropertyInfo(string Name, string Type, string? ValueType, string? Display = null, string? Description = null);

    /// <summary>
    /// The prototype type kind info
    /// </summary>
    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(KindInfo)}")]
    public sealed record KindInfo(string Name, string? Meta, string? Display = null, string? Description = null);

    #endregion
}
