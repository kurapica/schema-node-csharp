using SchemaNode.Runtime;

namespace SchemaNode.Property.Core;

/// <summary>
/// The type is used, so features can check if not changable,
/// This is a runtime property, so won't be tracked by the property
/// </summary>
public sealed class Used : Property<bool>;


/// <summary>
/// The used property provider for checking
/// </summary>
public sealed class UsedProvider : IPropertyProvider
{
    /// <summary>
    /// The shared single userd provider
    /// </summary>
    public static UsedProvider Single { get; } = new UsedProvider();

    static Used _used = new Used();

    public IEnumerable<T> GetProperties<T>() where T : IProperty
    {
        if (typeof(T) == typeof(Used)) yield return (T)(object)_used;
    }

    T? IPropertyProvider.GetProperty<T>() where T : class
    {
        if (typeof(T) == typeof(Used)) return (T)(object)_used;
        return null;
    }

    static UsedProvider() {
        _used.SetValue(true);
    }
}