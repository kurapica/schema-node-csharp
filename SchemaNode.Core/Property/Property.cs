using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Function;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Runtime;
using SchemaNode.Utility;

namespace SchemaNode.Property;

/// <summary>
/// Represents a property with name and value
/// </summary>
public interface IProperty
{
    private static readonly ConcurrentDictionary<Type, string> _names = [];
    private static readonly ConcurrentDictionary<Type, bool> _stackable = [];
    private static readonly ConcurrentDictionary<Type, bool> _static = [];
    private static readonly ConcurrentDictionary<Type, bool> _noinherit = [];
    private static readonly ConcurrentDictionary<Type, bool> _savable = [];

    /// <summary>
    /// Gets the property name
    /// </summary>
    public string Name => _names.GetOrAdd(GetType(), static t => t.GetPropertyName());
    
    /// <summary>
    /// Whether the property is stackable, which means the property from different sources can be used together.
    /// For example, for the same name constraint property, 
    /// if stackable, all the constraints will be checked, the data isn't valid if any constraint check falied, 
    /// if not stackable, the constraints result will override the previous
    /// </summary>
    public bool Stackable => _stackable.GetOrAdd(GetType(), static t => t.GetMetaProperty<Stackable>()?.Value ?? false);

    /// <summary>
    /// Whether the property is static, which means the property value cannot be modified by relation system.
    /// </summary>
    public bool Static => _static.GetOrAdd(GetType(), static t => t.GetMetaProperty<Static>()?.Value ?? false);

    /// <summary>
    /// Whether the property is savable, which means the property type is defined as schema type.
    /// </summary>
    public bool Savable => _savable.GetOrAdd(GetType(), static t => t.GetMetaProperty<SchemaType>()?.HasValue ?? false);

    /// <summary>
    /// The property is inheritable, which means the property can be inherited by property access chain.
    /// </summary>
    public bool Inheritable => !_noinherit.GetOrAdd(GetType(), static t => t.GetMetaProperty<NoInherit>()?.Value ?? false);

    /// <summary>
    /// The property has value
    /// </summary>
    bool HasValue { get; }

    /// <summary>
    /// Sets the property value
    /// </summary>
    void SetValue<T>(T value);

    /// <summary>
    /// Gets the property value
    /// </summary>
    T? GetValue<T>(bool matchType = false);
    
    /// <summary>
    /// The property value type
    /// </summary>
    Type Type { get; }

    /// <summary>
    /// The source of the property
    /// </summary>
    IValueAccess? Source { get; set; }

    /// <summary>
    /// CombineProperties the property with another property of the same type, if the current property has no value, it will take the value from the other property.
    /// If return true means the other property is combined into the current property.
    /// If return false and the property is stackable, the other property can be used together with the current property.
    /// </summary>
    bool Combine(IProperty other, ISchemaRuntime? runtime = null);
    
    /// <summary>
    /// Whether the properties are equal, used for stackable property, if the properties are equal, the other property will be ignored.
    /// </summary>
    bool Equals(IProperty other);

    /// <summary>
    /// Apply the property effect to the target
    /// </summary>
    void Effect(IValueAccess target);

    /// <summary>
    /// Clear the property effect rom the target
    /// </summary>
    void Clear(IValueAccess target);

    /// <summary>
    /// Whether to apply the relation to the property immediately.
    /// </summary>
    bool InitWithRelation(IRelation relation, IValueAccess owner, IValueAccess target);

    /// <summary>
    /// Convert the property value to introspection info
    /// </summary>
    JsonNode? ToIntrospection(ISchemaContext context);
}

/// <summary>
/// The property with value of type T
/// </summary>
public abstract class Property<T> : IProperty
{
    /// <summary>
    /// The property source
    /// </summary>
    public IValueAccess? Source { get; set; }

    /// <summary>
    /// The property value
    /// </summary>
    public T? Value { get; private set; }

    /// <summary>
    /// Sets the property value
    /// </summary>
    public virtual void SetValue<TValue>(TValue value) => Value = value.ConvertTo<T>();

    /// <summary>
    /// Gets the value
    /// </summary>
    public virtual TV? GetValue<TV>(bool matchType = false) => HasValue && (!matchType || Value!.GetType().IsAssignableTo(typeof(TV))) ? Value.ConvertTo<TV>() : default(TV?);

    /// <inheritdoc/>
    public virtual bool Combine(IProperty other, ISchemaRuntime? runtime = null)
    {
        if (other.GetType() != GetType()) return false;
        if (HasValue || !other.HasValue) return false;
        SetValue(other.GetValue<object>());
        return true;
    }
    
    /// <inheritdoc/>
    public virtual bool Equals(IProperty other)
    {
        if (other.GetType() != GetType()) return false;
        if (HasValue != other.HasValue) return false;
        return !HasValue || Equals(other.GetValue<object>(), GetValue<object>());
    }

    /// <inheritdoc/>
    public virtual void Effect(IValueAccess target)
    {
    }

    /// <inheritdoc/>
    public virtual void Clear(IValueAccess target)
    {
    }

    /// <inheritdoc/>
    public virtual JsonNode? ToIntrospection(ISchemaContext context)
    {
        if (!HasValue) return null;
        return Value.ToJsonNode();
    }

    /// <inheritdoc/>
    public virtual bool InitWithRelation(IRelation relation, IValueAccess owner, IValueAccess target) => true;

    /// <summary>
    /// Check the value is not empty
    /// </summary>
    public virtual bool HasValue => !SystemLogic.isempty(Value);
    
    /// <summary>
    /// The property value type
    /// </summary>
    public Type Type => typeof(T);
}
