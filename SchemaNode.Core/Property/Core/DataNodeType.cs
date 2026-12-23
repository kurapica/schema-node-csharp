using SchemaNode.Attribute;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using System.Collections;

namespace SchemaNode.Property.Core;

/// <summary>
/// Declares the data node type used to create the runtime data node for a schema type or a schema field
/// </summary>
public sealed class DataNodeType : Property<Type>
{
    /// <inheritdoc/>
    public override void SetValue<TValue>(TValue value)
    {
        if (value is not Type nodeType || !typeof(IValueAccess).IsAssignableFrom(nodeType))
            throw new InvalidOperationException($"The data node type must be a type implementing {nameof(IValueAccess)}");
        base.SetValue(nodeType);
    }
}

/// <summary>
/// Resolves the declared data node type for a schema type. The array form (a node owning elements)
/// and the element form are told apart by the shape of the declared node type, so a prototype can
/// declare the array form once and both the array node and its element pick the matching shape.
/// </summary>
internal static class DataNodeTypeResolver
{
    /// <summary>
    /// Whether the given node type describes an array node, which owns its elements
    /// </summary>
    public static bool IsArrayNodeType(Type? nodeType)
        => nodeType is not null && typeof(IEnumerable).IsAssignableFrom(nodeType);

    /// <summary>
    /// Gets the declared data node type of the schema type matching the requested shape, the array
    /// node type is never used as an element node type and vice versa
    /// </summary>
    public static Type? GetDeclared(Type? schemaType, bool array)
    {
        if (schemaType is null) return null;

        foreach (DataNodeType meta in schemaType.GetMetaProperties<DataNodeType>())
        {
            if (!meta.HasValue || meta.Value is null) continue;
            if (IsArrayNodeType(meta.Value) == array) return meta.Value;
        }

        return null;
    }

    /// <summary>
    /// Gets the array node type of an array schema. The array schema itself declares it when it has
    /// a schema type, otherwise the declaration of the element prototype is used, so declaring the
    /// array form on the element prototype is enough for every array field of that prototype.
    /// </summary>
    public static Type? GetArrayNodeType(NodeSchema? arraySchema, NodeSchema? elementSchema)
        => GetDeclared(arraySchema?.Type, true) ?? GetDeclared(elementSchema?.Type, true);
}
