using SchemaNode.AI.Runtime;

namespace SchemaNode.UnitTest.AI;

/// <summary>
/// Tests for the tool workflow resolution: public workflows, per conversation workflows and the
/// workflow that hosts the current AI call.
/// </summary>
[TestClass]
public class AIChatToolWorkflowsTest
{
    [TestMethod]
    public void ResolveToolWorkflows_MergesPublicAndRequestedUniquely()
    {
        string?[] publicWorkflows = ["system.workflow.query", " system.workflow.save ", ""];
        string?[] requestedWorkflows = ["System.SchemaType.Query", "user.workflow.extra", null];

        IReadOnlyList<string> result = AIChatRuntime.ResolveToolWorkflows(
            publicWorkflows,
            requestedWorkflows,
            hostingWorkflow: null);

        CollectionAssert.AreEqual(
            new[] { "system.workflow.query", "system.workflow.save", "user.workflow.extra" },
            result.ToArray());
    }

    [TestMethod]
    public void ResolveToolWorkflows_ExcludesTheHostingWorkflow()
    {
        string?[] publicWorkflows = ["system.workflow.query", "system.workflow.aigenerate"];
        string?[] requestedWorkflows = ["System.SchemaType.AIGenerate", "user.workflow.extra"];

        IReadOnlyList<string> result = AIChatRuntime.ResolveToolWorkflows(
            publicWorkflows,
            requestedWorkflows,
            hostingWorkflow: "system.workflow.aigenerate");

        CollectionAssert.AreEqual(
            new[] { "system.workflow.query", "user.workflow.extra" },
            result.ToArray());
    }
}
