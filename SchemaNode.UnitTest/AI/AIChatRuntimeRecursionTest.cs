using SchemaNode.AI.Runtime;

namespace SchemaNode.UnitTest.AI;

/// <summary>
/// Tests for the AI tool recursion policy. Public tools are implicit and must never re-enter an
/// active workflow; explicitly requested tools may re-enter a workflow up to the configured bound.
/// </summary>
[TestClass]
public class AIChatRuntimeRecursionTest
{
    private static AIWorkflowCallChain Chain(params string[] workflows)
    {
        AIWorkflowCallChain? chain = null;
        foreach (string workflow in workflows)
            chain = new AIWorkflowCallChain(chain, workflow);
        return chain!;
    }

    [TestMethod]
    public void PublicTool_HidesHostingWorkflow()
    {
        AIWorkflowCallChain chain = Chain("my.workflow");

        IReadOnlyList<string> names = AIChatRuntime.ResolveToolWorkflows(
            ["my.workflow", "system.schema.introspection.getentrykinds"],
            [],
            chain,
            4);

        CollectionAssert.AreEqual(
            new[] { "system.schema.introspection.getentrykinds" },
            names.ToArray());
    }

    [TestMethod]
    public void PublicTool_HidesEveryActiveChainWorkflow()
    {
        AIWorkflowCallChain chain = Chain("outer", "inner");

        IReadOnlyList<string> names = AIChatRuntime.ResolveToolWorkflows(
            ["outer", "inner", "public"],
            [],
            chain,
            4);

        CollectionAssert.AreEqual(new[] { "public" }, names.ToArray());
    }

    [TestMethod]
    public void ExplicitTool_AllowsHostingWorkflow()
    {
        AIWorkflowCallChain chain = Chain("my.workflow");

        IReadOnlyList<string> names = AIChatRuntime.ResolveToolWorkflows(
            [],
            ["my.workflow"],
            chain,
            4);

        CollectionAssert.AreEqual(new[] { "my.workflow" }, names.ToArray());
    }

    [TestMethod]
    public void ExplicitTool_StopsAtRecursionLimit()
    {
        AIWorkflowCallChain chain = Chain("my.workflow", "my.workflow");

        Assert.AreEqual(0, AIChatRuntime.ResolveToolWorkflows([], ["my.workflow"], chain, 2).Count);
        Assert.AreEqual(1, AIChatRuntime.ResolveToolWorkflows([], ["my.workflow"], chain, 3).Count);
    }

    [TestMethod]
    public void ExplicitTool_IsAllowedAfterPublicDuplicateWasRejected()
    {
        AIWorkflowCallChain chain = Chain("my.workflow");

        IReadOnlyList<string> names = AIChatRuntime.ResolveToolWorkflows(
            ["my.workflow"],
            ["my.workflow"],
            chain,
            4);

        CollectionAssert.AreEqual(new[] { "my.workflow" }, names.ToArray());
    }

    [TestMethod]
    public void Resolve_PreservesOrder_AndDeduplicates()
    {
        IReadOnlyList<string> names = AIChatRuntime.ResolveToolWorkflows(
            ["a", "b", "A"],
            ["b", "c", "c"],
            null,
            4);

        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, names.ToArray());
    }

    [TestMethod]
    public void RecursionLimitBelowOne_IsTreatedAsOne()
    {
        AIWorkflowCallChain chain = Chain("my.workflow");

        Assert.AreEqual(0, AIChatRuntime.ResolveToolWorkflows([], ["my.workflow"], chain, 0).Count);
        Assert.AreEqual(1, AIChatRuntime.ResolveToolWorkflows([], ["my.workflow"], null, 0).Count);
    }
}
