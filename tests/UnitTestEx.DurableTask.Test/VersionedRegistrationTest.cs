using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Verifies that registry adaptation preserves orchestrator and activity version identities.</summary>
/// <remarks>The pinned in-process SDK host does not propagate a start version to dispatch (the raw SDK host behaves identically), so these tests prove preservation (no collision) rather than versioned dispatch.</remarks>
[TestFixture]
public sealed class VersionedRegistrationTest
{
    /// <summary>Unversioned and versioned registrations of the same orchestrator or activity name coexist rather than colliding at startup as unversioned duplicates.</summary>
    /// <param name="discovered">Whether to use the fluent builder (registry callback) rather than the raw tester-scoped SDK host.</param>
    /// <param name="versionOrchestrator">Whether to add a version 2 orchestrator alongside the unversioned one.</param>
    /// <param name="versionActivity">Whether to add a version 2 activity alongside the unversioned one.</param>
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public async Task VersionedRegistrationsArePreserved(bool discovered, bool versionOrchestrator, bool versionActivity)
    {
        using var test = GenericTester.Create<DurableEntryPoint>();
        void Register(DurableTaskRegistry registry)
        {
            registry.AddOrchestratorFunc<string, string>("VersionedFlow", (context, input) => context.CallActivityAsync<string>("VersionedActivity", input));
            if (versionOrchestrator)
                registry.AddOrchestrator("VersionedFlow", new TaskVersion("2"), () => new VersionTwoOrchestrator());

            registry.AddActivityFunc<string, string>("VersionedActivity", (context, input) => $"v1:{input}");
            if (versionActivity)
                registry.AddActivity("VersionedActivity", new TaskVersion("2"), () => new VersionTwoActivity());
        }

        if (discovered)
        {
            await using var run = await test.DurableTask().ConfigureRegistry(Register).Orchestrator<string, string>("VersionedFlow").StartAsync("x");
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("v1:x"));
            return;
        }

        await using var host = await test.StartDurableTaskTestHostAsync(Register);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string instanceId = await host.Client.ScheduleNewOrchestrationInstanceAsync("VersionedFlow", "x", cts.Token);
        var state = await host.Client.WaitForInstanceCompletionAsync(instanceId, getInputsAndOutputs: true, cts.Token);
        Assert.That(state.RuntimeStatus, Is.EqualTo(OrchestrationRuntimeStatus.Completed), state.FailureDetails?.ToString());
        Assert.That(state.ReadOutputAs<string>(), Is.EqualTo("v1:x"));
    }

    /// <summary>The version 2 orchestrator calls the version 2 activity.</summary>
    private sealed class VersionTwoOrchestrator : TaskOrchestrator<string, string>
    {
        /// <inheritdoc/>
        public override async Task<string> RunAsync(TaskOrchestrationContext context, string input)
            => $"v2:{await context.CallActivityAsync<string>("VersionedActivity", input, new TaskOptions { Version = new TaskVersion("2") })}";
    }

    /// <summary>The version 2 activity.</summary>
    private sealed class VersionTwoActivity : TaskActivity<string, string>
    {
        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult($"v2:{input}");
    }
}
