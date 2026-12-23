﻿﻿﻿﻿using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Function;
using SchemaNode.Runtime;
using SchemaNode.Schema;
using SchemaNode.Struct;
using static SchemaNode.Utility.WorkflowConstant;

namespace SchemaNode.Function;


[Meta<SchemaType>(NS_SYSTEM_SCHEMA_REFLECT_WORKFLOW)]
public static class SystemReflectWorkflow
{
    /// <summary>
    /// The workflow type has arguments
    /// </summary>
    public static async Task<bool> hasargs(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowType))] string workflow)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflow) ? await context.GetNodeTypeAsync<Runtime.WorkflowType>(workflow).ConfigureAwait(false) : null;
        return workflowType?.Args?.Length > 0;
    }

    /// <summary>
    /// Gets the workflow payload type
    /// </summary>
    public static async Task<string?> getpayloadtype(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowType))] string workflow)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflow) ? await context.GetNodeTypeAsync<Runtime.WorkflowType>(workflow).ConfigureAwait(false) : null;
        return workflowType?.Payload?.Name;
    }

    /// <summary>
    /// Checks if the workflow type's payload type match the given type
    /// </summary>
    public static async Task<bool> withpayload(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowType))] string workflow,
        [Meta<SchemaType>(typeof(Schema.ValueType))] string? type = null)
    {
        var returnType = !string.IsNullOrWhiteSpace(type) ? await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false) : null;
        if (returnType == null) return true;
        var workflowType = !string.IsNullOrWhiteSpace(workflow) ? await context.GetNodeTypeAsync<Runtime.WorkflowType>(workflow).ConfigureAwait(false) : null;
        if (workflowType == null) return false;
        return workflowType.Payload != null && workflowType.Payload.IsAssignableTo(returnType);
    }

    /// <summary>
    /// Check if the workflow is not forkable(can be used as sub-workflow)
    /// </summary>
    public static async Task<bool> notforkable(SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.WorkflowType))] string workflow)
    {
        var workflowType = !string.IsNullOrWhiteSpace(workflow) ? await context.GetNodeTypeAsync<Runtime.WorkflowType>(workflow).ConfigureAwait(false) : null;
        return workflowType?.IsForkable == false;
    }

    /// <summary>
    /// Gets the arguments of the function schema
    /// </summary>
    public static async Task<List<EntryAccess<string>>> getaccessentries(SchemaContext context,
        FuncArg[]? args,
        WorkflowStepSchema[]? steps,
        string[]? previous = null,
        [Meta<CollectionAccess>(true)] bool? isCollection = null,
        string? path = null,
        [Meta<EntryRoot>(true)] string? root = null)
    {
        if (!string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(path) && !path.Equals(root, StringComparison.OrdinalIgnoreCase) && !path.StartsWith($"{root}.", StringComparison.OrdinalIgnoreCase))
            return []; // not access-able
        path ??= root;

        List<Entry<string>> first = [];
        IValueTypeAccess? valueType = null;
        Entry<string>? curr = null;

        // arguments
        if (args is { Length: > 0 })
        {
            foreach (FuncArg arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg.Name) || string.IsNullOrWhiteSpace(arg.Type)) continue;
                var fieldType = await context.GetNodeTypeAsync<IValueTypeAccess>(arg.Type).ConfigureAwait(false);
                if (fieldType == null) continue;

                //Check if the argument is variadic
                if (arg.GetProperty<Variadic>()?.Value == true)
                    fieldType = await context.GetArrayNodeTypeAsync(fieldType);
                if (fieldType == null) continue;

                var entry = new Entry<string> { Value = arg.Name, HasChildren = (isCollection == true || fieldType is not Runtime.ArrayType) && fieldType.HasAccessEntries };
                entry.SetProperty<Display, LocaleString>(arg.GetProperty<Display>()?.Value ?? arg.Name);
                first.Add(entry);
                if (curr == null && !string.IsNullOrWhiteSpace(path) &&
                    (path.Equals(arg.Name, StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith($"{arg.Name}.", StringComparison.OrdinalIgnoreCase)))
                {
                    valueType = fieldType;
                    if (isCollection == true && valueType is Runtime.ArrayType ar)
                        valueType = ar.Element;
                    curr = entry;
                }
            }
        }

        // expressions
        HashSet<string>? prevNodes;
        if (steps is { Length: > 0 })
        {
            if (previous is { Length: > 0 })
            {
                prevNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                addPrevious(previous);
                steps = steps.Where(p => prevNodes.Contains(p.Name)).ToArray();
            }

            foreach (var node in steps)
            {
                if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Type)) continue;
                var workflowType = await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(node.Type).ConfigureAwait(false);
                if (workflowType?.Payload == null) continue;

                var entry = new Entry<string> { Value = node.Name, HasChildren = (isCollection == true || workflowType.Payload is not Runtime.ArrayType) && workflowType.Payload.HasAccessEntries };
                entry.SetProperty<Display, LocaleString>(node.GetProperty<Display>()?.Value ?? node.Name);
                first.Add(entry);

                if (curr == null && !string.IsNullOrWhiteSpace(path) &&
                    (path.Equals(node.Name, StringComparison.OrdinalIgnoreCase) ||
                     path.StartsWith($"{node.Name}.", StringComparison.OrdinalIgnoreCase)))
                {
                    valueType = workflowType.Payload;
                    if (isCollection == true && valueType is Runtime.ArrayType ar)
                        valueType = ar.Element;
                    curr = entry;
                }
            }
        }

        // build the access entries
        List<EntryAccess<string>> result = [new() { Children = first.ToArray() }];

        while (valueType != null)
        {
            var accessEntry = new EntryAccess<string>();
            Entry<string>[] accesses = valueType is not Runtime.ArrayType ? valueType.GetAccessEntries().ToArray() : [];
            if (curr != null)
            {
                accessEntry.Entry = new Entry<string> { Value = curr.Value, HasChildren = accesses.Length > 0 };
                accessEntry.Entry.SetProperty<Display, LocaleString>(curr.GetProperty<Display>()?.Value ?? curr.Value);
            }
            accessEntry.Children = accesses;

            // check next part
            IValueTypeAccess? next = null;
            Entry<string>? nextCurr = null;
            foreach (var a in accesses)
            {
                string n = a.Value;
                var nvtype = valueType.GetAccessValueType(n);
                if (curr != null) a.Value = $"{curr.Value}.{n}";
                if (nvtype is Runtime.ArrayType) a.HasChildren = false;
                if (!string.IsNullOrWhiteSpace(path) && (path.Equals(a.Value, StringComparison.OrdinalIgnoreCase) ||
                                                         path.StartsWith($"{a.Value}.", StringComparison.OrdinalIgnoreCase)))
                {
                    next = nvtype;
                    nextCurr = a;
                }
            }
            result.Add(accessEntry);
            valueType = next;
            curr = nextCurr;
        }

        // cut
        if (!string.IsNullOrWhiteSpace(root))
            result = result.SkipWhile(r => (r.Entry?.Value.Length ?? 0) < root.Length).ToList();
        return result;

        void addPrevious(string[]? prevs)
        {
            if (prevs == null || prevs.Length == 0) return;
            foreach (var n in steps)
            {
                if (prevNodes.Contains(n.Name)) continue;
                if (prevs.Any(p => p.Equals(n.Name, StringComparison.CurrentCulture)))
                {
                    prevNodes!.Add(n.Name);
                    addPrevious(n.Previous);
                }
            }
        }
    }

    /// <summary>
    /// Gets the access value type
    /// </summary>
    public static async Task<string?> getaccessvaluetype(SchemaContext context, FuncArg[]? args, WorkflowStepSchema[]? steps, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string[] paths = path.Split('.', 2, StringSplitOptions.RemoveEmptyEntries);
        Runtime.ValueType? valueType = null;

        var type = args?.FirstOrDefault(f => f.Name.Equals(paths[0], StringComparison.OrdinalIgnoreCase))?.Type;
        if (type is not null)
        {
            valueType = await context.GetNodeTypeAsync<Runtime.ValueType>(type).ConfigureAwait(false);
        }
        else
        {
            type = steps?.FirstOrDefault(f => f.Name.Equals(paths[0], StringComparison.OrdinalIgnoreCase))?.Type;
            valueType = !string.IsNullOrWhiteSpace(type) ? (await context.GetNodeTypeAsync<Runtime.WorkflowNodeType>(type).ConfigureAwait(false))?.Payload : null;
        }
        if (valueType is null) return null;
        for (int i = 1; i < paths.Length; i++)
        {
            if (valueType is Runtime.ArrayType ar) valueType = ar.Element;
            valueType = valueType?.GetAccessValueType(paths[i]) as Runtime.ValueType;
        }
        return valueType?.Name;
    }
}