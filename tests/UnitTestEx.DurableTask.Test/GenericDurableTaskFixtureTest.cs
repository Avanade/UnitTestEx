using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Uses the ordinary generic tester fixture to schedule and drive a session-owned workflow.</summary>
[TestFixture]
public sealed class GenericDurableTaskFixtureTest : WithGenericTester<DurableEntryPoint>
{
    /// <summary>Raises an external event through a session and observes it without taking host ownership.</summary>
    [Test]
    public async Task GenericFixtureDrivesSession()
    {
        await using var session = await Test.DurableTask().WithSelfDiscovery()
            .ConfigureRegistry(registry => registry.AddActivityFunc<string, string>("MockWork", (_, _) => "session"))
            .StartHostAsync();
        string id = await session.Client.ScheduleNewOrchestrationInstanceAsync("ScopedFlow", new FlowInput("work", TimeSpan.FromSeconds(3)));
        await session.WaitForCustomStatusAsync(id, metadata => metadata.ReadCustomStatusAs<string>() == "Waiting");
        await session.RaiseEventAsync(id, "Approval", "approved");
        await using (var run = session.Observe<string>(id))
        {
            var result = await run.WaitForCompletionAsync();
            result.AssertCompleted();
            Assert.That(result.Output, Does.EndWith("|session|approved"));
        }
        await session.WaitForStateAsync(id, Microsoft.DurableTask.Client.OrchestrationRuntimeStatus.Completed);
        Assert.That(session.Client, Is.Not.Null);
    }
}
