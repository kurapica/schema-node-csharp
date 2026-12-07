using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Context;
using SchemaNode.Enum.Workflow;
using SchemaNode.Event;
using SchemaNode.Function;
using SchemaNode.Property;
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
/// Regression tests for the workflow defects found in review.
/// </summary>
[TestClass]
public class WorkflowRegressionTest : AppTestBase
{
    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);

        // SchemaType definition and step schemas live in SchemaNode.SchemaType, which the test host does not scan by default.
        services.AddAppSchemaAssemblies(typeof(BaseWorkflow).Assembly);
    }

    [TestMethod]
    public async Task Workflow_WithPayload_AcceptsSubWorkflowWithMatchingPayload()
    {
        NodeSchema schema = new()
        {
            Namespace = "test",
            Name = "withpayload",
            Kind = NODE_KIND_WORKFLOW,
        };
        schema.SetProperty<WorkflowProperty, WorkflowSchema>(new WorkflowSchema
        {
            Payload = "system.string",
            Steps = [new WorkflowStepSchema { Name = "start", Type = "system.workflow.control.exit" }],
        });

        Assert.IsTrue(await Context.SaveSchemaAsync(schema), "The workflow definition should be saved.");

        WorkflowRuntimeType? workflowType = await Context.GetNodeTypeAsync<WorkflowRuntimeType>(schema.FullName);
        Assert.IsNotNull(workflowType, "The saved workflow should be loaded as a workflow type.");
        Assert.IsNotNull(workflowType.Payload, "The workflow payload type should be resolved from the definition.");

        // The Valid relation of WorkflowCall.SchemaType uses this function, which must read the workflow payload type.
        Assert.IsTrue(await SystemReflectWorkflow.withpayload(Context, schema.FullName, "system.string"),
            "A sub-workflow declaring the same payload type should be accepted.");
        Assert.IsFalse(await SystemReflectWorkflow.withpayload(Context, schema.FullName, "system.int"),
            "A sub-workflow whose payload type differs should be rejected.");
    }

    [TestMethod]
    public async Task EventDispatcher_SubscribePlainEventType_DoesNotThrowAndDispatches()
    {
        DefaultEventDispatcher dispatcher = new();
        List<BaseEvent> received = [];

        using IDisposable subscription = dispatcher.SubscribeEvent<BaseEvent>(typeof(PlainTestEvent), e =>
        {
            lock (received) received.Add(e);
        });

        Assert.IsTrue(await DispatchUntilAsync(dispatcher, new PlainTestEvent(), () =>
        {
            lock (received) return received.Count > 0;
        }), "A plain (non-generic) event should be delivered to its subscriber.");

        lock (received)
            Assert.IsInstanceOfType(received[0], typeof(PlainTestEvent));
    }

    [TestMethod]
    public async Task EventDispatcher_SubscribePlainEventTypeByTopic_DoesNotThrowAndDispatches()
    {
        DefaultEventDispatcher dispatcher = new();
        int count = 0;

        using IDisposable subscription = dispatcher.SubscribeTopicEvent<BaseEvent>(typeof(PlainTestEvent), "plain/topic", _ => Interlocked.Increment(ref count));

        Assert.IsTrue(await DispatchUntilAsync(dispatcher, new PlainTestEvent(), () => Volatile.Read(ref count) > 0),
            "A plain (non-generic) event should be delivered to its topic subscriber.");
    }

    [TestMethod]
    public async Task EventDispatcher_SubscribeClosedGenericEventType_MatchesOpenDefinition()
    {
        DefaultEventDispatcher dispatcher = new();
        int count = 0;

        using IDisposable subscription = dispatcher.SubscribeEvent<BaseEvent>(typeof(GenericTestEvent<int>), _ => Interlocked.Increment(ref count));

        Assert.IsTrue(await DispatchUntilAsync(dispatcher, new GenericTestEvent<int>(), () => Volatile.Read(ref count) > 0),
            "A closed generic event type should still be subscribed by its open generic definition.");
    }

    [TestMethod]
    public async Task WorkflowStatus_RunningNode_ReportsRunningInsteadOfTerminated()
    {
        WorkflowRuntimeType workflow = await SaveWorkflowAsync("suspend",
            new WorkflowStepSchema { Name = "start", Type = DelayType, Args = [DelayArg(5000)] });

        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context);
        Assert.IsNotNull(context, "The workflow should be started.");

        try
        {
            Assert.IsTrue(await WaitUntilAsync(() => context.GetWorkflowStatus("start") == WorkflowStatus.Running),
                "The delay node should be running while it waits.");

            Assert.AreEqual(WorkflowStatus.Running, context.GetWorkflowStatus(),
                "A suspended workflow must not be reported as terminated.");
        }
        finally
        {
            await context.TerminateAsync();
        }
    }

    [TestMethod]
    public async Task Done_ForkKeyMissing_MarksNodeErrorInsteadOfStayingRunning()
    {
        // the 'forked' step declares a fork key that the workflow payload does not provide
        WorkflowRuntimeType workflow = await SaveWorkflowAsync("forkkey",
            new WorkflowStepSchema { Name = "start", Type = DelayType, Args = [DelayArg(0)] },
            new WorkflowStepSchema
            {
                Name = "forked",
                Type = DelayType,
                Args = [DelayArg(0)],
                Previous = ["start"],
                Fork = true,
                ForkKey = ["id"],
            },
            new WorkflowStepSchema { Name = "tail", Type = DelayType, Args = [DelayArg(0)], Previous = ["forked"] });

        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context);
        Assert.IsNotNull(context, "The workflow should be started.");

        try
        {
            Assert.IsTrue(await WaitUntilAsync(() => context.GetWorkflowStatus("forked") == WorkflowStatus.Error),
                "A fork without its key must fail the node instead of leaving it running.");
            Assert.IsNotNull(context.GetWorkflowError(), "The fork failure should be reported as the workflow error.");
        }
        finally
        {
            await context.TerminateAsync();
        }
    }

    [TestMethod]
    public async Task Done_Fork_ForwardsForkedLogsToRootObserver()
    {
        WorkflowRuntimeType workflow = await SaveWorkflowAsync("forklog",
            new WorkflowStepSchema { Name = "start", Type = DelayType, Args = [DelayArg(0)] },
            new WorkflowStepSchema
            {
                Name = "forked",
                Type = DelayType,
                Args = [DelayArg(0)],
                Previous = ["start"],
                Fork = true,
            },
            new WorkflowStepSchema { Name = "tail", Type = DelayType, Args = [DelayArg(0)], Previous = ["forked"] });

        List<WorkflowLog> logs = [];
        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context, log =>
        {
            lock (logs) logs.Add(log);
        });
        Assert.IsNotNull(context, "The workflow should be started.");

        try
        {
            Assert.IsTrue(await WaitUntilAsync(() =>
            {
                lock (logs) return logs.Any(l => l.Step is not null && l.Inner is not null);
            }), "The forked context logs should be forwarded to the root observer.");
        }
        finally
        {
            await context.TerminateAsync();
        }
    }

    [TestMethod]
    public async Task Load_InvalidGraph_ReportsErrorWithoutThrowing()
    {
        // a previous node that is not declared
        WorkflowRuntimeType missing = await SaveWorkflowAsync("badschema",
            new WorkflowStepSchema { Name = "start", Type = DelayType, Args = [DelayArg(0)] },
            new WorkflowStepSchema { Name = "next", Type = DelayType, Args = [DelayArg(0)], Previous = ["missing"] });
        Assert.IsFalse(string.IsNullOrEmpty(missing.Error), "A previous node that is not declared should fail the load.");
        Assert.IsNull(await missing.ProcessWorkflowAsync(Context), "A broken definition must not start.");

        // two entry nodes
        WorkflowRuntimeType entries = await SaveWorkflowAsync("twostart",
            new WorkflowStepSchema { Name = "first", Type = DelayType, Args = [DelayArg(0)] },
            new WorkflowStepSchema { Name = "second", Type = DelayType, Args = [DelayArg(0)] });
        Assert.IsFalse(string.IsNullOrEmpty(entries.Error), "A workflow must have exactly one entry node.");
    }

    [TestMethod]
    public async Task ReturnNode_SetsWorkflowPayloadAndTerminatesEarly()
    {
        WorkflowRuntimeType workflow = await SaveWorkflowAsync("returning",
            new WorkflowStepSchema { Name = "start", Type = DelayType, Args = [DelayArg(0)] },
            new WorkflowStepSchema
            {
                Name = "result",
                Type = "system.workflow.control.return<system.string>",
                Payload = "system.string",
                Args = [new CallArg { Value = JsonValue.Create("done") }],
                Previous = ["start"],
            },
            new WorkflowStepSchema { Name = "after", Type = DelayType, Args = [DelayArg(0)], Previous = ["result"] });

        List<WorkflowLog> logs = [];
        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context, log =>
        {
            lock (logs) logs.Add(log);
        });
        Assert.IsNotNull(context, "The workflow should be started.");

        try
        {
            Assert.IsTrue(await WaitUntilAsync(() =>
            {
                lock (logs) return logs.Any(l => l.Step is null);
            }), "The return node should terminate the workflow.");

            WorkflowLog? terminal;
            lock (logs) terminal = logs.LastOrDefault(l => l.Step is null);

            Assert.AreEqual("done", terminal?.Payload?.ToString(),
                "The payload of the done return node should be the workflow result.");
            Assert.AreEqual(WorkflowStatus.Done, context.GetWorkflowStatus("result"),
                "The return node should be done before the workflow is terminated.");

            lock (logs)
                Assert.IsFalse(logs.Any(l => l.Step?.Name == "after"),
                    "Nodes after the return node must not be processed.");
        }
        finally
        {
            await context.TerminateAsync();
        }
    }

    private const string DelayType = "system.workflow.control.delay";

    private static CallArg DelayArg(long duration) => new() { Value = JsonValue.Create(duration) };

    private async Task<WorkflowRuntimeType> SaveWorkflowAsync(string name, params WorkflowStepSchema[] steps)
    {
        NodeSchema schema = new()
        {
            Namespace = "test",
            Name = name,
            Kind = NODE_KIND_WORKFLOW,
        };
        schema.SetProperty<WorkflowProperty, WorkflowSchema>(new WorkflowSchema
        {
            Payload = "system.string",
            Steps = steps,
        });

        Assert.IsTrue(await Context.SaveSchemaAsync(schema), $"The workflow definition {name} should be saved.");

        WorkflowRuntimeType? workflowType = await Context.GetNodeTypeAsync<WorkflowRuntimeType>(schema.FullName);
        Assert.IsNotNull(workflowType, $"The workflow definition {name} should be loaded as a workflow type.");
        return workflowType;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeout = 10000)
    {
        for (int i = 0; i < timeout / 50; i++)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    /// <summary>
    /// The subscription is scheduled on the default scheduler, so raise the event until the handler is observed.
    /// </summary>
    private static async Task<bool> DispatchUntilAsync(DefaultEventDispatcher dispatcher, BaseEvent @event, Func<bool> delivered)
    {
        for (int i = 0; i < 60; i++)
        {
            if (delivered()) return true;
            dispatcher.DispatchEvent(@event);
            await Task.Delay(50);
        }
        return delivered();
    }

    /// <summary>
    /// A plain (non-generic) event, the shape of every built-in application event.
    /// </summary>
    public class PlainTestEvent : BaseEvent
    {
        /// <inheritdoc />
        public override string Topic => "plain/topic";
    }

    /// <summary>
    /// A generic event, used to ensure the open generic definition still matches.
    /// </summary>
    public class GenericTestEvent<T> : BaseEvent;
}

/// <summary>
/// A recursive sub workflow call must not keep a scheduler worker while the child runs, otherwise
/// the recursion deadlocks as soon as its depth reaches the fixed worker count.
/// </summary>
[TestClass]
public class WorkflowProcessRecursionTest : AppTestBase
{
    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddAppSchemaAssemblies(typeof(BaseWorkflow).Assembly);

        // a single worker: the old blocking process node would never let the sub workflow start
        services.AddSingleton<IWorkflowScheduler>(_ => new DefaultWorkflowScheduler(1));
    }

    [TestMethod]
    public async Task Process_RecursiveSubWorkflow_CompletesWithSingleWorker()
    {
        const int depth = 4;

        WorkflowStepSchema decide = new()
        {
            Name = "decide",
            Type = "system.workflow.call<system.bool>",
        };
        decide.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.logic.gt",
            Args =
            [
                new CallArg { Type = "system.int", Source = "depth" },
                new CallArg { Type = "system.int", Value = JsonValue.Create(0) },
            ],
        });

        WorkflowStepSchema ifstop = new()
        {
            Name = "ifstop",
            Type = "system.workflow.control.break",
            Previous = ["decide"],
            Args =
            [
                new CallArg { Type = "system.bool", Source = "decide" },
                new CallArg { Type = "system.bool", Value = JsonValue.Create(false) },
            ],
        };

        WorkflowStepSchema decdepth = new()
        {
            Name = "decdepth",
            Type = "system.workflow.call<system.int>",
            Previous = ["ifstop"],
        };
        decdepth.SetProperty<CallProperty, FuncCall>(new FuncCall
        {
            Func = "system.math.subtract",
            Args =
            [
                new CallArg { Type = "system.int", Source = "depth" },
                new CallArg { Type = "system.int", Value = JsonValue.Create(1) },
            ],
        });

        WorkflowStepSchema recur = new()
        {
            Name = "recur",
            Type = "system.workflow.process<system.string>",
            Previous = ["decdepth"],
        };
        recur.SetProperty<ProcessProperty, WorkflowCall>(new WorkflowCall
        {
            Workflow = "test.recursive",
            Payload = "system.string",
            Args = [new CallArg { Type = "system.int", Source = "decdepth" }],
        });

        WorkflowStepSchema done = new()
        {
            Name = "done",
            Type = "system.workflow.control.return<system.string>",
            Previous = ["recur"],
            Args = [new CallArg { Type = "system.string", Value = JsonValue.Create("ok") }],
        };

        NodeSchema schema = new()
        {
            Namespace = "test",
            Name = "recursive",
            Kind = NODE_KIND_WORKFLOW,
        };
        schema.SetProperty<WorkflowProperty, WorkflowSchema>(new WorkflowSchema
        {
            Payload = "system.string",
            Args = [new FuncArg { Name = "depth", Type = "system.int" }],
            Steps = [decide, ifstop, decdepth, recur, done],
        });

        Assert.IsTrue(await Context.SaveSchemaAsync(schema), "The recursive workflow definition should be saved.");

        WorkflowRuntimeType? workflow = await Context.GetNodeTypeAsync<WorkflowRuntimeType>(schema.FullName);
        Assert.IsNotNull(workflow, "The recursive workflow should be loaded as a workflow type.");
        Assert.IsNull(workflow.Error, workflow.Error);

        TaskCompletionSource<WorkflowLog> terminal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkflowContext? context = await workflow.ProcessWorkflowAsync(Context, [JsonValue.Create(depth)], log =>
        {
            if (log.Step is null) terminal.TrySetResult(log);
        });
        Assert.IsNotNull(context, "The recursive workflow should be started.");

        try
        {
            Assert.AreSame(terminal.Task, await Task.WhenAny(terminal.Task, Task.Delay(30000)),
                "The recursive sub workflow should finish instead of starving the scheduler.");

            WorkflowLog result = await terminal.Task;
            Assert.IsNull(result.Message, "The recursive workflow should finish without an error.");
            Assert.AreEqual("ok", result.Payload?.ToString());
        }
        finally
        {
            if (context.GetWorkflowStatus() != WorkflowStatus.Terminated)
                await context.TerminateAsync();
        }
    }
}
