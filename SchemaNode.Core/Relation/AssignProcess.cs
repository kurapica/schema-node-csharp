using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Utility;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Relation;

/// <summary>
/// The relation assign
/// </summary>
public class AssignProcess : IRelationProcess
{
    // The assign property
    private IProperty? _value;

    /// <inheritdoc/> 
    public async Task LoadAsync(SchemaContext context, RelationSchema schema, IValueTypeAccess owner, string?[] kinds, CancellationToken token = default)
    {
        var value = schema.GetProperty<Assign>()?.GetValue<object>();
        var nodeKind = owner.GetAccessValueType(schema.Target)?.Kind;
        var kind = nodeKind != null ? (context.Runtime as SchemaRuntime)?.GetSchemaKindByNodeKind(nodeKind): null;
        if (kind != null && !kinds.Any(k => kind.Equals(k))) kinds = kinds.Append(kind).ToArray();

        var propType = (await context.GetPropertyType(schema.Property, token, kinds).ConfigureAwait(false))?.GetCsharpType();
        if (propType != null && propType.IsAssignableTo(typeof(IProperty)))
        {
            _value = Activator.CreateInstance(propType) as IProperty;
            _value?.SetValue(value);
        }
    }

    /// <inheritdoc/> 
    public bool hasDepends => false;

    /// <inheritdoc/> 
    public void Attach(IRelation relation, IValueAccess owner, IValueAccess target)
    {
    }

    /// <inheritdoc/> 
    public void Detach(IRelation relation, IValueAccess owner, IValueAccess target)
    {
    }

    /// <inheritdoc/> 
    public Task<object?> ProcessAsync(SchemaContext context, IValueAccess owner, IValueAccess target)
        => Task.FromResult(_value?.GetValue<object>());

    public bool TryGetValue<T>(out T? ret)
    {
        ret = default(T?);
        try
        {
            if (_value is null) return true;
            ret = _value.GetValue<T>();
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Declare relation call field for the relation
/// </summary>
[Meta<ForSchema>(SCHEMA_KIND_NODE_RELATION)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_RELATION}.assign")]
[Meta<Property.Record.RelationKind>("assign", 0)]
[Meta<RelationProcess>(typeof(AssignProcess))]
[Relation<Visible, Call>(nameof(Assign), NS_SYSTEM_LOGIC_EQ, $"@{nameof(RelationSchema.Kind)}", "assign")]
[Relation<OverrideType, Call>(nameof(Assign), $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}",
    $"@{nameof(RelationSchema.ValueType)}")]
public class Assign : Property<object>
{
    public override void SetValue<TValue>(TValue value)
    {
        if (value is object[] { Length: 2 } objs && objs[0] is Type ptype)
        {
            IProperty? prop = Activator.CreateInstance(ptype) as IProperty;
            prop?.SetValue(objs[1]);
            base.SetValue(prop?.GetValue<object>());
        }
        else
        {
            base.SetValue(value);
        }
    }
}
