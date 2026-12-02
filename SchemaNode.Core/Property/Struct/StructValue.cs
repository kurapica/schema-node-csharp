using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Node;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Property;
using SchemaNode.Runtime;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Property.Struct;

[Meta<Alias>("struct")]
[Meta<ForSchema>(SCHEMA_KIND_NODE_STRUCT)]
[Meta<OfNodeKind>(NODE_KIND_PROPERTY)]
[Meta<SchemaType>($"{NS_SYSTEM_SCHEMA_PROP_STRUCT}.valid")]
[Meta<Default>(true)]
[Meta<InVisible>(true)] // root only
[Meta<Static>(true)]
public sealed class StructValue : Property<bool>, IConstraintProperty
{
    public override bool HasValue => true;

    public async Task<bool?> ValidateStructAsync(SchemaContext context, StructNode node, CancellationToken token = default)
    {
        // An absent (empty) struct carries no inner constraints and no relation evaluation;
        // whether the struct itself is required is decided by the constraints attached to
        // the field that holds it, which are validated by the parent struct.
        if (node.IsEmpty) return null;

        StructType type = (node.Type as StructType)!;

        // Validate by fields
        foreach (var field in type.GetFields().Where(f => f.Type != null && f.DisplayOnly != true))
        {
            if (node.GetAccessValue(field.Name) is not {} dataNode) continue;
            
            // validate the fields
            foreach (IConstraintProperty constraint in field.Constraints)
            {
                bool? result = await constraint.ValidateAsync(context, dataNode, token).ConfigureAwait(false);
                if (result.HasValue) dataNode.RecordConstraint(constraint, result.Value);
            }
        }

        // validate by relations
        await type.ValidateWithRelationsAsync(context, node, token).ConfigureAwait(false);
        return null;
    }
}