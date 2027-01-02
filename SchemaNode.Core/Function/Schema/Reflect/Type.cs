using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Struct;
using static SchemaNode.Utility.Constant;
using ArrayType = SchemaNode.Runtime.ArrayType;
using NodeKind = SchemaNode.Property.Record.NodeKind;
using ValueType = SchemaNode.Schema.ValueType;
// ReSharper disable InconsistentNaming

namespace SchemaNode.Function.Reflect;

[Meta<SchemaType>(NS_SYSTEM_SCHEMA_REFLECT_TYPE)]
public static class Type
{
    /// <summary>
    /// Gets the usage schema type of the given type
    /// </summary>
    public static async Task<string?> getusagetype(SchemaContext context, [Meta<SchemaType>(typeof(AnyType))] string name, bool arrayElement = false)
    {
        var nodeType = string.IsNullOrWhiteSpace(name) ? null : await context.GetNodeTypeAsync(name).ConfigureAwait(false);
        if (arrayElement && nodeType is ArrayType arr) nodeType = arr.Element;
        SchemaRuntime? runtime = context.Runtime as SchemaRuntime;
        return runtime != null && nodeType != null ? runtime.GetUsageSchema(runtime.GetSchemaKindByNodeKind(nodeType.Kind)) : null;
    }
    
    /// <summary>
    /// Gets the full names and labels of the schema nodes under the namespace with the given name
    /// </summary>
    public static async Task<List<EntryAccess<string>>> gettypeentries(SchemaContext context,
        [Meta<SchemaType>(typeof(AnyType))] string? name = null, 
        [Meta<EntryRoot>(true)] string? root = null)
    {
        if (!string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(name) && !name.Equals(root, StringComparison.OrdinalIgnoreCase) && !name.StartsWith($"{root}.", StringComparison.OrdinalIgnoreCase))
            return []; // not access-able
        
        var ns = await context.GetNodeTypeAsync<Runtime.NodeType>(string.IsNullOrWhiteSpace(name) ? (root ?? "") : name).ConfigureAwait(false);
        if (ns == null) return [];

        List<EntryAccess<string>> result = [];
        IOrderProperty[] types = typeof(NodeKind).GetRecordedValues().ToArray();
        while (ns != null)
        {
            var access = new EntryAccess<string>();
            if (!string.IsNullOrWhiteSpace(ns.Name))
            {
                access.Entry = new Entry<string>()
                {
                    Value = ns.Name,
                    HasChildren =  ns.Kind == NODE_KIND_NAMESPACE
                };
                access.Entry.SetProperty<Display, LocaleString>(ns.GetProperty<Display>()?.Value ?? ns.Name);
            }
            if (ns is Runtime.NamespaceType nt)
            {
                access.Children = nt.GetNodeSchemas().OrderBy(p => types.FirstOrDefault(t => p.Kind.Equals(t.GetValue<string>(), StringComparison.OrdinalIgnoreCase))?.Order ?? 99).Select(s =>
                {
                    var entry = new Entry<string>
                    {
                        Value = s.FullName,
                        HasChildren = s.Kind == NODE_KIND_NAMESPACE
                    };
                    var display = s.GetProperty<Display>();
                    if (display != null) entry.SetProperty(display);
                    return entry;
                }).ToArray();
            }
            result.Add(access);
            ns = ns.Namespace;
            if (!string.IsNullOrWhiteSpace(root) && root.Equals(ns?.Name, StringComparison.OrdinalIgnoreCase)) break;
        }
        result.Reverse();
        return result;
    }
    
    /// <summary>
    /// Gets the global access access entries
    /// </summary>
    public static async Task<List<EntryAccess<string>>> getglobalaccessentries(SchemaContext context)
    {
        IEnumerable<IValueAccessPathHandler>? handlers = (context.Runtime as SchemaRuntime)?.GetRuntimeItem(typeof(IValueAccessPathHandler)) as IEnumerable<IValueAccessPathHandler>;
        if (handlers is null) return [];
        return [
            new EntryAccess<string>{
                Children = handlers.Select(h => {
                    var entry = new Entry<string>();
                    entry.Value = h.Path;
                    entry.SetProperty<Display, LocaleString>(h.Display);
                    return entry;
                }).ToArray()
            }
        ];
    }

    /// <summary>
    /// Gets the self access for scalar types
    /// </summary>
    public static async Task<List<EntryAccess<string>>> getselfaccessentries(SchemaContext context)
    {
        var entry = new Entry<string>();
        entry.Value = NODE_SELF;
        entry.SetProperty<Display, LocaleString>(nameof(NODE_SELF));
        return [
            new EntryAccess<string>{
                Children = [entry]
            }
        ];
    }

    /// <summary>
    /// Gets the sub entries of the value type
    /// </summary>
    public static async Task<List<EntryAccess<string>>> getaccessentries(SchemaContext context,
        [Meta<SchemaType>(typeof(AnyType))] string name,
        string? path = null, 
        [Meta<EntryRoot>(true)]
        string? root = null)
    {
        if (!string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(path) && !path.Equals(root, StringComparison.OrdinalIgnoreCase) && !path.StartsWith($"{root}.", StringComparison.OrdinalIgnoreCase))
            return []; // not access-able
        path ??= root;
        
        IValueTypeAccess? valueType = !string.IsNullOrWhiteSpace(name) ? await context.GetNodeTypeAsync<IValueTypeAccess>(name).ConfigureAwait(false) : null;
        if (valueType == null) return [];

        List<EntryAccess<string>> result = [];
        Entry<string>? curr = null;
        while (valueType != null)
        {
            var accessEntry = new EntryAccess<string>();
            Entry<string>[] accesses = valueType.GetAccessEntries().ToArray();
            if (curr != null)
            {
                accessEntry.Entry = new Entry<string> { Value = curr.Value, HasChildren = accesses.Length > 0 };
                accessEntry.Entry.SetProperty<Display, LocaleString>(curr.GetProperty<Display>()?.Value ?? curr.Value);
            }
            accessEntry.Children = accesses;
            
            // check next part
            IValueTypeAccess? next = null;
            foreach (var a in accesses)
            {
                string n = a.Value;
                if (curr != null) a.Value = $"{curr.Value}.{n}";
                if (!string.IsNullOrWhiteSpace(path) && (a.Value.Equals(path, StringComparison.OrdinalIgnoreCase) || 
                                                         path.StartsWith($"{a.Value}.", StringComparison.OrdinalIgnoreCase)))
                {
                    next = valueType.GetAccessValueType(n);
                    curr = a;
                }
            }
            result.Add(accessEntry);
            valueType = next;
        }

        // cut
        if (!string.IsNullOrWhiteSpace(root))
            result = result.SkipWhile(r => (r.Entry?.Value.Length ?? 0) < root.Length).ToList();
        return result;
    }

    /// <summary>
    /// Gets the access type of the value type
    /// </summary>
    public static async Task<string> getaccessvaluetype(SchemaContext context,
        [Meta<SchemaType>(typeof(AnyType))] string name,
        string access)
    {
        var valueType = !string.IsNullOrWhiteSpace(name) ? await context.GetNodeTypeAsync<IValueTypeAccess>(name).ConfigureAwait(false) : null;
        if (valueType == null) return "";
        return string.IsNullOrWhiteSpace(access) ? valueType.Name : (valueType.GetAccessValueType(access)?.Name ?? "");
    }

    public static async Task<bool> isnodekind(SchemaContext context,
        [Meta<SchemaType>(typeof(AnyType))] string? name,
        bool? matchArrayElement,
        [Meta<SchemaType>(typeof(SchemaNode.Enum.NodeKind))] params string[] kinds)
    {
        // An empty name addresses the root namespace, which has no registered type entry but is
        // still a namespace; look it up on the runtime instead of treating it as "not found".
        Runtime.NodeType? nodeType = string.IsNullOrWhiteSpace(name)
            ? (context.Runtime as SchemaRuntime)?.RootNamespace
            : await context.GetNodeTypeAsync(name).ConfigureAwait(false);
        if (nodeType == null) return false;
        foreach (var kind in kinds)
        {
            if (nodeType.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) ||
                matchArrayElement == true && nodeType is ArrayType arr && arr.Element?.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) == true) 
                return true;
        }
        return false;
    }

    /// <summary>
    /// Checks if value type of the give access from the type match the given schema kinds
    /// </summary>
    public static async Task<bool> isnodekindaccess(SchemaContext context,
        [Meta<SchemaType>(typeof(AnyType))] string name,
        string access,
        bool matchArrayElement,
        [Meta<SchemaType>(typeof(SchemaNode.Enum.NodeKind))] params string[] kinds)
    {
        IValueTypeAccess? nodeType = string.IsNullOrWhiteSpace(name) ? null : await context.GetNodeTypeAsync<Runtime.ValueType>(name).ConfigureAwait(false);
        nodeType = nodeType?.GetAccessValueType(access);
        if (nodeType == null) return false;
        foreach (var kind in kinds)
        {
            if (nodeType.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) ||
                matchArrayElement && nodeType is ArrayType arr && arr.Element?.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) == true) 
                return true;
        }
        return false;
    }

    /// <summary>
    /// Gets the schema kind of the schema node with the given name
    /// </summary>
    public static async Task<string?> getschemakind(SchemaContext context, [Meta<SchemaType>(typeof(AnyType))] string name)
    {
        var nodeType = string.IsNullOrWhiteSpace(name) ? null : await context.GetNodeTypeAsync(name).ConfigureAwait(false);
        return nodeType?.Kind != null ? (context.Runtime as SchemaRuntime)?.GetSchemaKindByNodeKind(nodeType.Kind) : null;
    }

    /// <summary>
    /// Checks if the schema kind of the schema node with the given name is a value schema kind
    /// </summary>
    /// <param name="context"></param>
    /// <param name="name"></param>
    /// <returns></returns>
    public static async Task<bool> isvaluekind(SchemaContext context, [Meta<SchemaType>(typeof(AnyType))] string name)
    {
        var nodeType = string.IsNullOrWhiteSpace(name) ? null : await context.GetNodeTypeAsync(name).ConfigureAwait(false);
        // A value kind is exactly a runtime ValueType (scalar, enum, struct or array). Checking the
        // type directly keeps the result independent of the record registry population order.
        return nodeType is Runtime.ValueType;
    }
    
    /// <summary>
    /// Checks if the type is assignable to other value type
    /// </summary>
    public static async Task<bool> isassignableto(SchemaContext context, [Meta<SchemaType>(typeof(ValueType))] string type, bool matchArrayElement, [Meta<SchemaType>(typeof(ValueType))] params string[] targets)
    {
        var typeNode = string.IsNullOrWhiteSpace(type) ? null : await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false);
        if (typeNode == null) return false;
        foreach (var target in targets)
        {
            var targetNode = string.IsNullOrWhiteSpace(target) ? null : await context.GetNodeTypeAsync<Runtime.ValueType>(target).ConfigureAwait(false);
            if (targetNode != null && (typeNode.IsAssignableTo(targetNode) || matchArrayElement && typeNode is ArrayType { Element: not null } arr && arr.Element.IsAssignableTo(targetNode))) return true;
        }
        return false;
    }

    /// <summary>
    /// Checks if the type match the given generic type with parameters
    /// </summary>
    public static async Task<bool> isgenericmatch(SchemaContext context, [Meta<SchemaType>(typeof(ValueType))] string type, [Meta<SchemaType>(typeof(ValueType))] string genericType, [Meta<SchemaType>(typeof(ValueType))] params string[] genericParams)
    {
        var checkType = !string.IsNullOrWhiteSpace(type) ? await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false) : null;
        if (checkType == null) return false;
        var genType = !string.IsNullOrWhiteSpace(genericType) ? await context.GetNodeTypeAsync<Runtime.ValueType>(genericType).ConfigureAwait(false) : null;
        if (genType == null || !genType.IsGenericDefinition || genericParams.Length != genType.Generics!.Count || genericParams.Any(string.IsNullOrWhiteSpace)) return false;
        var matchType = await context.GetNodeTypeAsync<Runtime.ValueType>($"{genType.Name}<${string.Join(',', genericParams)}>").ConfigureAwait(false);
        return matchType != null && matchType.IsAssignableTo(checkType);
    }

    /// <summary>
    /// The type is indexable
    /// </summary>
    public static async Task<bool> isindexable(SchemaContext context, [Meta<SchemaType>(typeof(ValueType))] string type)
    {
        var typeNode = string.IsNullOrWhiteSpace(type) ?  null : await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false);
        return typeNode?.IsIndexable ?? false;
    }
}