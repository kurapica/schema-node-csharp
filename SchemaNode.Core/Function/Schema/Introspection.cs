using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Enum;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Scalar;
using SchemaNode.Schema;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using System.Xml.Linq;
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
    /// Gets the node kinds
    /// </summary>
    public static async Task<KindInfo[]> getnodekinds(SchemaContext context)
    {
        var nodeKind = await context.GetNodeTypeAsync<Runtime.EnumType>(typeof(NodeKind).GetSchemaType()!).ConfigureAwait(false);
        if (nodeKind is null) return [];
        var kinds = (await nodeKind.GetEnumEntryAccessAsync(context, null).ConfigureAwait(false) ?? []).FirstOrDefault()?.Children;
        return kinds?.Select(k => new KindInfo(k.Value, null,
                k.GetProperty<Display>()?.ToIntrospection(context)?.ToString(),
                k.GetProperty<Description>()?.ToIntrospection(context)?.ToString()
        )).ToArray() ?? [];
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
                propType.GetProperty<Display>()?.ToIntrospection(context)?.ToString(), 
                propType.GetProperty<Description>()?.ToIntrospection(context)?.ToString()
            ));
        }
        return properties;
    }

    /// <summary>
    /// Gets the node schema of the give semantic type
    /// </summary>
    public static async Task<NodeSchema?> getschema(SchemaContext context, string? type = null)
    {
        var schemaType = await context.GetNodeTypeAsync(type ?? "").ConfigureAwait(false);
        if (schemaType is null) return null;
        return schemaType.SchemaRef?.ToIntrospection(context) as NodeSchema;
    }

    /// <summary>
    /// Gets the sub types of the given semantic type, only namespace type has sub types
    /// </summary>
    public static async Task<NodeSchemaInfo[]> getsubschemas(SchemaContext context, string? type = null, string? kind = null, bool? onlyType = false)
    {
        if (type != null && type.StartsWith(NS_SYSTEM_SCHEMA, StringComparison.OrdinalIgnoreCase)) return [];
        var schemaType = await context.GetNodeTypeAsync<Runtime.NamespaceType>(type ?? "").ConfigureAwait(false);
        var schemas = schemaType?.GetNodeSchemas()?.Where(s => !s.FullName.StartsWith(NS_SYSTEM_SCHEMA, StringComparison.OrdinalIgnoreCase));
        if (kind != null) schemas = schemas?.Where(s => s.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase));
        if (onlyType == true) schemas = schemas?.Where(s => s.Kind != NODE_KIND_NAMESPACE);
        return schemas?.Select(x =>
        {
            var subNode = new NodeSchemaInfo(
                Name: x.Name,
                Namespace: x.Namespace ?? "",
                Kind: x.Kind,
                Display: x.GetProperty<Display>()?.ToIntrospection(context)?.ToString(),
                Description: x.GetProperty<Description>()?.ToIntrospection(context)?.ToString()
            );
            return subNode;
        }).ToArray() ?? [];
    }

    /// <summary>
    /// Gets the name of the node schema
    /// </summary>
    public static string getschemaname(SchemaContext context, NodeSchemaInfo schema) => $"{schema?.Namespace}.{schema?.Name}".Trim('.');

    #region Inner type


    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(NodeSchemaInfo)}")]
    public sealed record NodeSchemaInfo(string Namespace, string Name, string Kind, string? Display = null, string? Description = null);

    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(PropertyInfo)}")]
    public sealed record PropertyInfo(string Name, string Type, string? ValueType, string? Display = null, string? Description = null);

    /// <summary>
    /// The prototype type kind info
    /// </summary>
    [Meta<SchemaType>($"{NS_SYSTEM_SCHEMA}.{nameof(Introspection)}.{nameof(KindInfo)}")]
    public sealed record KindInfo(string Name, string? Meta, string? Display = null, string? Description = null);

    #endregion
}
