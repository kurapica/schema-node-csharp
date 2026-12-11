using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Runtime;
using SchemaNode.Struct;
using SchemaNode.Utility;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Common;

/// <summary>
/// The display property, which is used to specify the display information
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_PROPERTY)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_COMMON}.{nameof(Display)}")]
public class Display : Property<LocaleString>
{
    /// <inheritdoc/>
    public override void SetValue<TValue>(TValue value)
    {
        base.SetValue(value);
        Locale.Translate(Value);
    }

    /// <inheritdoc/>
    public override bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other.GetValue<LocaleString>() is not { } otherValue) return false;
        if (Value == null)
        {
            SetValue(otherValue);
            return true;
        }
        Value.Concat(otherValue);
        return true;
    }

    /// <inheritdoc/>
    public override JsonNode? ToIntrospection(ISchemaContext context)
    {
        if (!HasValue) return null;
        return Value?.ToString(context);
    }
}