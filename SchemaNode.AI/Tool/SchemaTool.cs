using Microsoft.Extensions.AI;
using SchemaNode.AI.Utility;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Property.Common;
using SchemaNode.Runtime;
using SchemaNode.Workflow;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SchemaNode.AI.Tool;

/// <summary>The model-facing description of one function tool.</summary>
internal sealed record SchemaToolDescriptor(
    string Name,
    string Workflow,
    IReadOnlyList<FunctionNodeArgument> Args);

/// <summary>
/// Exposes a function type as an <see cref="AIFunction"/>. The runtime does not care whether the
/// function contains one call node or many steps; it only waits for the terminal log and reads the
/// function payload as the tool result.
/// </summary>
internal sealed class SchemaTool : AIFunction
{
    private readonly SchemaContext _context;
    private readonly WorkflowType? _workflow;
    private readonly FunctionType? _function;
    private readonly JsonElement _schema;
    private readonly Action<WorkflowLog>? _onLog;

    public SchemaTool(SchemaContext context, WorkflowType workflow, string name, Action<WorkflowLog>? onLog = null)
    {
        _context = context;
        _workflow = workflow;
        _onLog = onLog;
        Name = name;
        SchemaType = workflow.Name;
        Description = workflow.GetProperty<Display>()?.Value?.ToString(context) ?? $"Executes the SchemaNode function '{workflow.Name}' and returns its payload as JSON.";
        _schema = BuildSchema(workflow.Args);
        Descriptor = new SchemaToolDescriptor(Name, SchemaType, workflow.Args);
    }

    public SchemaTool(SchemaContext context, FunctionType function, string name, Action<WorkflowLog>? onLog = null)
    {
        _context = context;
        _function = function;
        _onLog = onLog;
        Name = name;
        SchemaType = function.Name;
        Description = function.GetProperty<Display>()?.Value?.ToString(context) ?? $"Executes the SchemaNode function '{function.Name}' and returns its payload as JSON.";
        _schema = BuildSchema(function.Args);
        Descriptor = new SchemaToolDescriptor(Name, SchemaType, function.Args);
    }

    /// <inheritdoc />
    public override string Name { get; }

    /// <inheritdoc />
    public override string Description { get; }

    /// <inheritdoc />
    public override JsonElement JsonSchema => _schema;

    /// <summary>The function type name.</summary>
    public string SchemaType { get; }

    /// <summary>The descriptor used to describe the tool in the dynamic prompt.</summary>
    public SchemaToolDescriptor Descriptor { get; }

    /// <inheritdoc />
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        if (_workflow != null)
        {
            object?[] values = new object?[_workflow.Args.Length];
            for (int index = 0; index < _workflow.Args.Length; index++)
            {
                FunctionNodeArgument argument = _workflow.Args[index];
                values[index] = arguments.TryGetValue(argument.Name, out object? value) && value is not null
                    ? Convert(value)
                    : argument.Default;
            }

            _context.LogDebug($"[SchemaTool] Invoking tool '{Name}' with arguments: {string.Join(", ", values.Select(p => $"{p}"))}");

            WorkflowExecutionResult result = await WorkflowExecutor
                .RunAsync(_context, _workflow, values, _onLog, cancellationToken)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(result.Error))
            {
                JsonObject error = new() { ["error"] = result.Error };
                return error.ToJsonString(SchemaChatJson.Options);
            }

            return result.Payload?.ToJsonString(SchemaChatJson.Options) ?? "null";
        }
        else if (_function != null)
        {
            // A variadic argument is declared as one array, while the core call expects the values
            // as trailing arguments, so the array is flattened into separate arguments here.
            List<object?> values = [];
            foreach (FunctionNodeArgument argument in _function.Args)
            {
                object? value = arguments.TryGetValue(argument.Name, out object? raw) && raw is not null
                    ? raw
                    : argument.Default;

                if (argument.Variadic == true && TryExpandVariadic(value, out List<object?> items))
                    values.AddRange(items);
                else
                    values.Add(Convert(value));
            }

            _context.LogDebug($"[SchemaTool] Invoking tool '{Name}' with arguments: {string.Join(", ", values.Select(p => $"{p}"))}");

            try
            {
                object? result = await _function
                    .CallAsync<object?>(_context, values.ToArray(), token: cancellationToken)
                    .ConfigureAwait(false);
                return (result != null ? SchemaChatJson.ToJsonNode(result)?.ToJsonString(SchemaChatJson.Options) : null) ?? "null";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                JsonObject error = new() { ["error"] = ex.Message };
                return error.ToJsonString(SchemaChatJson.Options);
            }
        }
        return "null";
    }

    private static JsonElement BuildSchema(IReadOnlyList<FunctionNodeArgument> args)
    {
        JsonObject properties = [];
        JsonArray required = [];

        foreach (FunctionNodeArgument argument in args)
        {
            JsonObject property = new() { ["type"] = JsonTypeOf(argument.ValueType) ?? JsonTypeOf(argument.Type) };
            if (!string.IsNullOrWhiteSpace(argument.Type))
                property["description"] = argument.Type;
            if (argument.Variadic == true)
                property["type"] = "array";
            properties[argument.Name] = property;
            if (argument.Require)
                required.Add(argument.Name);
        }

        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = properties,
        };
        if (required.Count > 0)
            schema["required"] = required;

        return JsonSerializer.SerializeToElement(schema, SchemaChatJson.Options);
    }

    private static string JsonTypeOf(IValueTypeAccess? type)
    {
        return type switch
        {
            IntType => "integer",
            BoolType => "boolean",
            DecimalType => "number",
            DateType => "string",
            EnumType e => e.Type == Enum.EnumValueType.String ? "string" : "integer",
            StructType => "object",
            ArrayType => "array",
            ObjectType => "object",
            _ => "string"
        };
    }

    private static string JsonTypeOf(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return "string";
        if (type.Contains("int", StringComparison.OrdinalIgnoreCase)) return "integer";
        if (type.Contains("bool", StringComparison.OrdinalIgnoreCase)) return "boolean";
        if (type.Contains("number", StringComparison.OrdinalIgnoreCase)
            || type.Contains("decimal", StringComparison.OrdinalIgnoreCase)
            || type.Contains("float", StringComparison.OrdinalIgnoreCase)
            || type.Contains("double", StringComparison.OrdinalIgnoreCase)) return "number";
        if (type.Contains("array", StringComparison.OrdinalIgnoreCase)
            || type.Contains("list", StringComparison.OrdinalIgnoreCase)) return "array";
        if (type.Contains("struct", StringComparison.OrdinalIgnoreCase)
            || type.Contains("object", StringComparison.OrdinalIgnoreCase)) return "object";
        return "string";
    }

    /// <summary>
    /// Flattens a variadic argument value into the trailing call arguments.
    /// </summary>
    private static bool TryExpandVariadic(object? value, out List<object?> items)
    {
        switch (value)
        {
            case JsonElement { ValueKind: JsonValueKind.Array } element:
                items = element.EnumerateArray().Select(static item => Convert(item)).ToList();
                return true;
            case JsonArray array:
                items = array.Select(static item => (object?)item).ToList();
                return true;
            case null:
            case string:
            case JsonObject:
                break;
            case System.Collections.IEnumerable enumerable:
                items = enumerable.Cast<object?>().Select(static item => Convert(item)).ToList();
                return true;
        }

        items = [];
        return false;
    }

    private static object? Convert(object? value)
    {
        if (value is JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number => element.TryGetInt64(out long integer) ? integer : element.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => JsonNode.Parse(element.GetRawText()),
            };
        }

        return value;
    }
}

/// <summary>The outcome of one function tool execution.</summary>
internal sealed record WorkflowExecutionResult(JsonNode? Payload, string? Error, WorkflowStatus Status);

/// <summary>Starts a function and waits for the terminal log to read its payload.</summary>
internal static class WorkflowExecutor
{
    public static async Task<WorkflowExecutionResult> RunAsync(
        SchemaContext context,
        WorkflowType workflow,
        object?[] args,
        Action<WorkflowLog>? onLog,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (WorkflowLog log in workflow
                               .ProcessWorkflowStreamAsync(context, args, cancellationToken)
                               .ConfigureAwait(false))
            {
                onLog?.Invoke(log);

                // The engine emits a single context level log (Step == null) when the function ends.
                if (log.Step is not null) continue;

                JsonNode? payload = SchemaChatJson.ToJsonNode(log.Payload);

                // an empty payload is a valid result, only a real node error is reported
                string? error = log.Message switch
                {
                    JsonValue value => value.ToString(),
                    null => null,
                    _ => log.Message.ToJsonString(),
                };

                return new WorkflowExecutionResult(payload, error, log.Status);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WorkflowExecutionResult(null, ex.Message, WorkflowStatus.Error);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new WorkflowExecutionResult(null, $"The function '{workflow.Name}' ended without a terminal log.", WorkflowStatus.Error);
    }
}
