using SchemaNode.Context;
using SchemaNode.Property.Array;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Function;
using SchemaNode.Property.Struct;
using SchemaNode.Runtime;
using SchemaNode.Schema;

namespace SchemaNode.Node;

/// <summary>
/// The function arguments node, the variadic argument is always the last one
/// </summary>
public class FuncArgsNode : ArrayNode
{
    /// <summary>
    /// Whether the variadic argument is shown
    /// </summary>
    private bool _showVariadic = true;

    public FuncArgsNode(ISchemaContext? context, IValueTypeAccess type, object? value = null, IValueAccess? parent = null, params IPropertyProvider[] propertyProviders)
        : base(context, type, value, parent, propertyProviders)
    {
        if (!FullMode) return;

        // the arguments are immutable if the function is used, the flag comes from the ancestor node
        if (GetAncestorPropertyValue<Used, bool>())
            SetPropertyValue<ReadOnly, bool>(true, this, null);

        // variadic arguments are the last
        _showVariadic = GetPropertyValue<VariadicEnable, bool>() == true;

        // Un-modifiable
        if (GetAncestorPropertyValue<Used, bool>() == true)
        {
            SetPropertyValue<MinSize, long>(Count);
            SetPropertyValue<MaxSize, long>(Count);
            foreach(var arg in this)
            {
                arg.GetAccessValue(nameof(FuncArg.Name))?.SetPropertyValue<ReadOnly, bool>(true, this);
                arg.GetAccessValue(nameof(FuncArg.Type))?.SetPropertyValue<ReadOnly, bool>(true, this);
                var argDefine = arg.GetAccessValue(nameof(ArgDefine));
                if (argDefine != null)
                {
                    argDefine.GetAccessValue(nameof(Require))?.SetPropertyValue<ReadOnly, bool>(true, this);
                    argDefine.GetAccessValue(nameof(Variadic))?.SetPropertyValue<ReadOnly, bool>(true, this);
                }
            }

            RefreshVariadic();
        }
        else
        {
            RecordSubscription(SubscribeItem(_ => RefreshVariadic(), true), this);
        }
    }

    /// <summary>
    /// Refresh the variadic argument visibilityx  
    /// </summary>
    private void RefreshVariadic()
    {
        if (!FullMode) return;

        for (int i = 0; i < (!_showVariadic ? Count : Count - 1); i++)
        {
            IValueAccess? varidic = this.ElementAtOrDefault(i)?.GetAccessValue(nameof(ArgDefine))?.GetAccessValue(nameof(Variadic));
            varidic?.ClearValue();
            varidic?.SetPropertyValue<InVisible, bool>(true, this);
        }

        if (_showVariadic && Count > 0 && this[Count - 1] is IValueAccess last)
            last?.GetAccessValue(nameof(ArgDefine))?.GetAccessValue(nameof(Variadic))?.SetPropertyValue<InVisible, bool>(false, this);
    }
}
