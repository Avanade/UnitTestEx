using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Shares one API tester (and host) across tests where the application registers a real Durable Task worker plus an unrelated hosted service.</summary>
[TestFixture]
public sealed class DurableTaskWorkerApiTest : WithApiTester<Api.Program>
{
    private readonly HostedServiceCounter _counter = new();

    /// <inheritdoc/>
    protected override void OnConfiguration()
    {
        Test.UseAdditionalConfiguration([new("SpecialKey", "VerySpecialValue")]);
        Test.ConfigureServices(services => WorkerHostRegistration.Register(services, _counter));
        Test.UseDurableTask();
    }

    /// <summary>Builds the shared host before any test, as a shared fixture's set-up typically does.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp() => _ = Test.Services;

    /// <summary>Removes only the worker hosted service; the unrelated hosted service still runs and the host's tasks complete in-memory without any 'RemoveAll&lt;IHostedService&gt;()' workaround.</summary>
    [Test]
    public async Task WorkerRemovedOtherHostedServicesRun()
    {
        var hosted = Test.Services.GetServices<IHostedService>().ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(hosted.OfType<CountingHostedService>().Count(), Is.EqualTo(1));
            Assert.That(hosted.OfType<ProbeDurableWorker>(), Is.Empty);
            Assert.That(_counter.HostedStarts, Is.EqualTo(1));
            Assert.That(_counter.WorkerStarts, Is.Zero);
        });

        await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
            .Orchestrator<FlowInput, string>("ScopedFlow")
            .Activity<string, string>("MockWork", (_, _) => "api")
            .StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(100)));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        Assert.That(result.Output, Does.EndWith("|api|timeout"));
        run.Verify();
    }

    /// <summary>Each test owns its in-memory backend; a reused instance id neither conflicts nor leaks, and the shared host is never reset.</summary>
    /// <param name="iteration">The test iteration.</param>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task SharedHostReusedInstanceId(int iteration)
    {
        const string instanceId = "reused-order";
        await using var session = await Test.DurableTask().ConfigureRegistryFromHost()
            .ConfigureRegistry(registry => registry.AddActivityFunc<string, string>("MockWork", (_, _) => $"iteration-{iteration}"))
            .StartHostAsync();

        Assert.That(await session.Client.GetInstanceAsync(instanceId), Is.Null, "An earlier test's instance leaked into this backend.");
        await session.Client.ScheduleNewOrchestrationInstanceAsync("ScopedFlow", new FlowInput("work", TimeSpan.FromMilliseconds(50)), new StartOrchestrationOptions(instanceId));
        await using (var run = session.Observe<string>(instanceId))
        {
            var result = await run.WaitForCompletionAsync();
            result.AssertCompleted();
            Assert.That(result.Output, Does.EndWith($"|iteration-{iteration}|timeout"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(_counter.HostedStarts, Is.EqualTo(1), "The shared host was reset.");
            Assert.That(_counter.WorkerStarts, Is.Zero);
        });
    }

    /// <summary>Repeating 'UseDurableTask()' after the host is built is a no-op; a conflicting repeat fails.</summary>
    [Test]
    public void RepeatedUseDurableTaskIsNoOp()
    {
        Test.UseDurableTask();
        Assert.That(_counter.HostedStarts, Is.EqualTo(1));
        var ex = Assert.Throws<InvalidOperationException>(() => Test.UseDurableTask(removeWorkers: false));
        Assert.That(ex!.Message, Does.Contain("conflicting"));
    }
}
