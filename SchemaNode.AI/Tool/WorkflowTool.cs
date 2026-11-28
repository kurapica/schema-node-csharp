using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using SchemaNode.AI.Utility;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Property.Common;
using SchemaNode.Runtime;
using SchemaNode.Workflow;

namespace SchemaNode.AI.Tool;

/// <summary>The model-facing description of one workflow tool.</summary>
internal sealed record WorkflowToolDescriptor(
    string Name,
    string Workflow,
    IReadOnlyList<FunctionNodeArgument> Args);

/// <summary>
/// Exposes a workflow type as an <see cref="AIFunction"/>. The runtime does not care whether the
/// workflow contains one call node or many steps; it only waits for the terminal log and reads the
/// workflow payload as the tool result.
/// </summary>
internal sealed class WorkflowTool : AIFunction
{
    private readonly SchemaContext _context;
    private readonly WorkflowType _workflow;
    private readonly JsonElement _schema;

    public WorkflowTool(SchemaContext context, WorkflowType workflow, string name)
    {
        _context = context;
        _workflow = workflow;
        Name = name;
        Workflow = workflow.Name;
        Description = workflow.GetProperty<Display>()?.Value?.ToString(context) ?? $"Executes the SchemaNode workflow '{workflow.Name}' and returns its payload as JSON.";
        _schema = BuildSchema(workflow.Args);
        Descriptor = new WorkflowToolDescriptor(Name, Workflow, workflow.Args);
    }

    /// <inheritdoc />
    public override string Name { get; }

    /// <inheritdoc />
    public override string Description { get; }

    /// <inheritdoc />
    public override JsonElement JsonSchema => _schema;

    /// <summary>The workflow type name.</summary>
    public string Workflow { get; }

    /// <summary>The descriptor used to describe the tool in the dynamic prompt.</summary>
    public WorkflowToolDescriptor Descriptor { get; }

    /// <inheritdoc />
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        object?[] values = new object?[_workflow.Args.Length];
        for (int index = 0; index < _workflow.Args.Length; index++)
        {
            FunctionNodeArgument argument = _workflow.Args[index];
            values[index] = arguments.TryGetValue(argument.Name, out object? value) && value is not null
                ? Convert(value)
                : argument.Default;
        }

        WorkflowExecutionResult result = await WorkflowExecutor
            .RunAsync(_context, _workflow, values, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            JsonObject error = new() { ["error"] = result.Error };
            return error.ToJsonString(SchemaChatJson.Options);
        }

        return result.Payload?.ToJsonString(SchemaChatJson.Options) ?? "null";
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

    private static object? Convert(object value)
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

/// <summary>The outcome of one workflow tool execution.</summary>
internal sealed record WorkflowExecutionResult(JsonNode? Payload, string? Error, WorkflowStatus Status);

/// <summary>Starts a workflow and waits for the terminal log to read its payload.</summary>
internal static class WorkflowExecutor
{
    public static async Task<WorkflowExecutionResult> RunAsync(
        SchemaContext context,
        WorkflowType workflow,
        object?[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (WorkflowLog log in workflow
                               .ProcessWorkflowStreamAsync(context, args, cancellationToken)
                               .ConfigureAwait(false))
            {
                // The engine emits a single context level log (Step == null) when the workflow ends.
                if (log.Step is not null) continue;

                IValueAccess? payload = log.Payload as IValueAccess ?? log.Context.GetWorkflowPayload();
                string? error = log.Context.GetWorkflowError();
                if (payload is null && string.IsNullOrWhiteSpace(error))
                    error = $"The workflow '{workflow.Name}' finished without a payload.";

                return new WorkflowExecutionResult(ToJson(payload), error, log.Status);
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
        return new WorkflowExecutionResult(null, $"The workflow '{workflow.Name}' ended without a terminal log.", WorkflowStatus.Error);
    }

    private static JsonNode? ToJson(IValueAccess? value)
    {
        if (value is null) return null;

        object? raw;
        try
        {
            raw = value.GetValue<object>();
        }
        catch
        {
            raw = value;
        }

        return raw switch
        {
            null => null,
            JsonNode node => node.DeepClone(),
            JsonElement element => JsonNode.Parse(element.GetRawText()),
            _ => JsonSerializer.SerializeToNode(raw, SchemaChatJson.Options),
        };
    }
}
