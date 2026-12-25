using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Function;
using SchemaNode.Property;
using SchemaNode.Property.Function;
using SchemaNode.Schema;
using SchemaNode.Schema.Provider;
using SchemaNode.Service;
using SchemaNode.UnitTest.Base;
using SchemaNode.Workflow;
using SchemaNode.WorkflowNode;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.WorkflowConstant;
using WorkflowRuntimeType = SchemaNode.Runtime.WorkflowType;

namespace SchemaNode.UnitTest.Workflow;

/// <summary>
/// Variadic (params) arguments on the workflow side, the function call node and the sub workflow call.
/// </summary>
[TestClass]
public class WorkflowVariadicTest : AppTestBase
{
    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddAppSchemaAssemblies(typeof(BaseWorkflow).Assembly);
    }

    [TestMethod]
    public async Task WorkflowCall_VariadicSystemFunction_ExpandsTrailingArguments()
    {
        WorkflowStepSchema joined = new()
        {
            Name = "joined",
            Type = "system.workflow.call<system.string>",
        };
        joined.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.str.convert.join",
            Args =
            [
                new CallArg { Type = "system.string", Value = JsonValue.Create("-") },
                new CallArg { Type = "system.string", Value = JsonValue.Create("a") },
                new CallArg { Type = "system.string", Value = JsonValue.Create("b") },
                new CallArg { Type = "system.string", Value = JsonValue.Create("c") },
            ],
        });

        WorkflowRuntimeType workflow = await SaveWorkflowAsync("callvariadic", "system.string", [], joined,
            ReturnStep("done", "system.string", "joined", ["joined"]));

        WorkflowLog result = await RunAsync(workflow);
        Assert.IsNull(result.Message, result.Message?.ToString());
        Assert.AreEqual("a-b-c", result.Payload?.ToString());
    }

    [TestMethod]
    public async Task Process_VariadicWorkflowArg_BindsTrailingArguments()
    {
        FuncArg items = new() { Name = "items", Type = "system.string" };
        items.SetProperty<Variadic, bool>(true);

        WorkflowStepSchema len = new()
        {
            Name = "len",
            Type = "system.workflow.call<system.int>",
        };
        len.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.collection.length",
            Args = [new CallArg { Type = "system.list<system.string>", Source = "items" }],
        });

        WorkflowRuntimeType workflow = await SaveWorkflowAsync("variadic", "system.int", [items], len,
            ReturnStep("done", "system.int", "len", ["len"]));

        WorkflowLog result = await RunAsync(workflow, "a", "b", "c");
        Assert.IsNull(result.Message, result.Message?.ToString());
        Assert.AreEqual("3", result.Payload?.ToString());
    }

    [TestMethod]
    public async Task Process_VariadicWorkflowCall_FlattensCallSiteArguments()
    {
        FuncArg items = new() { Name = "items", Type = "system.string" };
        items.SetProperty<Variadic, bool>(true);

        WorkflowStepSchema len = new()
        {
            Name = "len",
            Type = "system.workflow.call<system.int>",
        };
        len.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.collection.length",
            Args = [new CallArg { Type = "system.list<system.string>", Source = "items" }],
        });

        await SaveWorkflowAsync("variadicchild", "system.int", [items], len,
            ReturnStep("done", "system.int", "len", ["len"]));

        WorkflowStepSchema call = new()
        {
            Name = "child",
            Type = "system.workflow.process<system.int>",
        };
        call.SetProperty<ProcessProperty, WorkflowCall>(new WorkflowCall
        {
            Workflow = "test.variadicchild",
            Payload = "system.int",
            Args =
            [
                new CallArg { Type = "system.string", Value = JsonValue.Create("a") },
                new CallArg { Type = "system.string", Value = JsonValue.Create("b") },
                new CallArg { Type = "system.string", Value = JsonValue.Create("c") },
            ],
        });

        WorkflowRuntimeType parent = await SaveWorkflowAsync("variadicparent", "system.int", [], call,
            ReturnStep("done", "system.int", "child", ["child"]));

        WorkflowLog result = await RunAsync(parent);
        Assert.IsNull(result.Message, result.Message?.ToString());
        Assert.AreEqual("3", result.Payload?.ToString());
    }

    [TestMethod]
    public async Task WorkflowCall_VariadicFunction_UnpacksArrayArgument()
    {
        FuncArg items = new() { Name = "items", Type = "system.list<system.string>" };

        WorkflowStepSchema joined = new()
        {
            Name = "joined",
            Type = "system.workflow.call<system.string>",
        };
        joined.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.str.convert.join",
            Args =
            [
                new CallArg { Type = "system.string", Value = JsonValue.Create("-") },
                new CallArg { Type = "system.list<system.string>", Source = "items" },
            ],
        });

        WorkflowRuntimeType workflow = await SaveWorkflowAsync("callarray", "system.string", [items], joined,
            ReturnStep("done", "system.string", "joined", ["joined"]));

        JsonArray list = ["a", "b", "c"];
        WorkflowLog result = await RunWithArgsAsync(workflow, list);
        Assert.IsNull(result.Message, result.Message?.ToString());
        Assert.AreEqual("a-b-c", result.Payload?.ToString());
    }

    [TestMethod]
    public async Task Process_VariadicWorkflowCall_UnpacksArrayArgument()
    {
        FuncArg items = new() { Name = "items", Type = "system.string" };
        items.SetProperty<Variadic, bool>(true);

        WorkflowStepSchema len = new()
        {
            Name = "len",
            Type = "system.workflow.call<system.int>",
        };
        len.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.collection.length",
            Args = [new CallArg { Type = "system.list<system.string>", Source = "items" }],
        });

        await SaveWorkflowAsync("variadicchildarray", "system.int", [items], len,
            ReturnStep("done", "system.int", "len", ["len"]));

        WorkflowStepSchema call = new()
        {
            Name = "child",
            Type = "system.workflow.process<system.int>",
        };
        call.SetProperty<ProcessProperty, WorkflowCall>(new WorkflowCall
        {
            Workflow = "test.variadicchildarray",
            Payload = "system.int",
            Args = [new CallArg { Type = "system.list<system.string>", Source = "items" }],
        });

        FuncArg listArg = new() { Name = "items", Type = "system.list<system.string>" };
        WorkflowRuntimeType parent = await SaveWorkflowAsync("variadicparentarray", "system.int", [listArg], call,
            ReturnStep("done", "system.int", "child", ["child"]));

        JsonArray list = ["a", "b", "c"];
        WorkflowLog result = await RunWithArgsAsync(parent, list);
        Assert.IsNull(result.Message, result.Message?.ToString());
        Assert.AreEqual("3", result.Payload?.ToString());
    }

    private async Task<WorkflowLog> RunWithArgsAsync(WorkflowRuntimeType workflow, params object?[] args)
    {
        TaskCompletionSource<WorkflowLog> terminal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context, args,
            log =>
            {
                if (log.Step is null) terminal.TrySetResult(log);
            });
        Assert.IsNotNull(context, "The workflow should start.");
        Assert.AreSame(terminal.Task, await Task.WhenAny(terminal.Task, Task.Delay(10000)), "The workflow should terminate.");
        return await terminal.Task;
    }

    private static WorkflowStepSchema ReturnStep(string name, string payload, string source, string[] previous)
        => new()
        {
            Name = name,
            Type = $"system.workflow.control.return<{payload}>",
            Previous = previous,
            Args = [new CallArg { Type = payload, Source = source }],
        };

    private async Task<WorkflowRuntimeType> SaveWorkflowAsync(string name, string payload, FuncArg[] args, params WorkflowStepSchema[] steps)
    {
        NodeSchema schema = new()
        {
            Namespace = "test",
            Name = name,
            Kind = NODE_KIND_WORKFLOW,
        };
        schema.SetProperty<WorkflowProperty, WorkflowSchema>(new WorkflowSchema
        {
            Payload = payload,
            Args = args,
            Steps = steps,
        });

        Assert.IsTrue(await Context.SaveSchemaAsync(schema), $"The workflow {name} should be saved.");
        WorkflowRuntimeType? workflow = await Context.GetNodeTypeAsync<WorkflowRuntimeType>(schema.FullName);
        Assert.IsNotNull(workflow);
        Assert.IsNull(workflow.Error, workflow.Error);
        return workflow;
    }

    private Task<WorkflowLog> RunAsync(WorkflowRuntimeType workflow, params string[] args)
        => RunWithArgsAsync(workflow, args.Select(a => (object?)JsonValue.Create(a)).ToArray());
}
