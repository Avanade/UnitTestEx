using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;
using UnitTestEx.Expectations;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Tests host-neutral SDK execution, tester-owned scopes, events and explicit overrides.</summary>
[TestFixture]
public sealed class HostNeutralDurableTaskTest
{
    /// <summary>Runs a discovered class orchestration with scoped activities and a verified mock.</summary>
    /// <param name="registry">Whether to reuse the application's SDK registration callback instead of discovery.</param>
    /// <param name="registered">Whether the application registers task classes themselves in DI.</param>
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task GenericTesterExecutesClassesWithApplicationScopes(bool registry, bool registered)
    {
        var scopes = new List<ScopedProbe>();
        using var tester = GenericTester.Create<DurableEntryPoint>();
        tester.ConfigureServices(services =>
        {
            services.AddScoped(_ =>
            {
                var probe = new ScopedProbe();
                lock (scopes) scopes.Add(probe);
                return probe;
            });
            if (registered)
            {
                services.AddScoped<ScopedOrchestrator>();
                services.AddScoped<ScopedActivity>();
            }
        });
        var builder = registry
            ? tester.DurableTask().ConfigureRegistry(RegisterApplication)
            : tester.DurableTask().WithSelfDiscovery().WithSelfDiscovery<ScopedOrchestrator>();
        using var mock = ActivityMock.InOrder(ActivityResponse.Next<string, string>(_ => "mock"));
        var run = await builder.Orchestrator<FlowInput, string>("ScopedFlow")
            .Activity<string, string>("MockWork", mock.InvokeAsync, options => options.Times(Times.Once()))
            .StartAsync(new FlowInput("work", TimeSpan.FromSeconds(3)));
        try
        {
            run.ExpectLogContains("Scoped work");
            await run.WaitForCustomStatusAsync(metadata => metadata.ReadCustomStatusAs<string>() == "Waiting");
            await run.WaitForStateAsync(OrchestrationRuntimeStatus.Running);
            await run.RaiseEventAsync("Approval", "approved");
            var result = await run.WaitForCompletionAsync();
            result.AssertCompleted();
            Assert.That(result.Metadata.ReadOutputAs<string>(), Does.EndWith("|mock|approved"));
            Assert.That(scopes, Has.Count.EqualTo(3));
            Assert.That(scopes.Count(probe => probe.Disposed), Is.EqualTo(2));
            var orchestration = scopes.Single(probe => !probe.Disposed);
            Assert.That(orchestration.Replays.Count, Is.GreaterThan(1));
            Assert.That(orchestration.Replays.Distinct().Count(), Is.EqualTo(registered ? 1 : orchestration.Replays.Count), "The scope is retained across episodes; an unregistered orchestrator is created per episode, as by the SDK.");
            mock.Verify();
            run.Verify();
        }
        finally { await run.DisposeAsync(); }
        Assert.That(scopes.All(probe => probe.Disposed), Is.True);
    }

    /// <summary>Executes a short wall-clock timeout rather than replacing the SDK clock.</summary>
    [Test]
    public async Task ShortInputSuppliedTimeoutCompletes()
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        await using var run = await tester.DurableTask().WithSelfDiscovery<ScopedOrchestrator>()
            .Orchestrator<FlowInput, string>("ScopedFlow")
            .Activity<string, string>("MockWork", (_, _) => "mock")
            .StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(100)));
        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        Assert.That(result.Metadata.ReadOutputAs<string>(), Does.EndWith("|mock|timeout"));
        run.Verify();
    }

    /// <summary>Preserves real activity failures as SDK metadata and managed expectations.</summary>
    [Test]
    public async Task FailingActivityRetainsFailureDetails()
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        await using var run = await tester.DurableTask().WithSelfDiscovery<ScopedOrchestrator>()
            .Orchestrator<FlowInput, string>("ScopedFlow")
            .StartAsync(new FlowInput("fail", TimeSpan.FromMilliseconds(100)));
        run.ExpectException().Type<DurableTaskOrchestrationException>("Scoped activity rejected input.");
        var result = await run.WaitForCompletionAsync();
        result.AssertFailed().AssertFailureCausedBy<InvalidOperationException>();
    }

    /// <summary>Reuses registrations in a directly started host and owns its application scopes.</summary>
    [Test]
    public async Task DirectHostUsesTesterServicesAndSeparateHostConfiguration()
    {
        var scopes = new List<ScopedProbe>();
        using var tester = GenericTester.Create<DurableEntryPoint>();
        tester.ConfigureServices(services => services.AddScoped(_ =>
        {
            var probe = new ScopedProbe();
            lock (scopes) scopes.Add(probe);
            return probe;
        }));
        await using (var host = await tester.StartDurableTaskTestHostAsync(registry =>
        {
            RegisterApplication(registry);
            registry.AddActivityFunc<string, string>("MockWork", (_, _) => "mock");
        }, services => services.AddSingleton(new HostOnlyService())))
        {
            Assert.That(host.Services.GetService<HostOnlyService>(), Is.Not.Null);
            Assert.That(tester.Services.GetService<HostOnlyService>(), Is.Null);
            string id = await host.Client.ScheduleNewOrchestrationInstanceAsync("ScopedFlow", new FlowInput("work", TimeSpan.FromMilliseconds(100)));
            var metadata = await host.Client.WaitForInstanceCompletionAsync(id, getInputsAndOutputs: true).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(metadata!.RuntimeStatus, Is.EqualTo(OrchestrationRuntimeStatus.Completed), metadata.FailureDetails?.ErrorMessage ?? metadata.SerializedOutput);
            Assert.That(scopes, Has.Count.EqualTo(3));
        }
        Assert.That(scopes.All(probe => probe.Disposed), Is.True);
    }

    /// <summary>Shares the application's ordinary SDK registry registration method.</summary>
    private static void RegisterApplication(DurableTaskRegistry registry)
    {
        registry.AddOrchestrator<ScopedOrchestrator>();
        registry.AddActivity<ScopedActivity>();
    }

    /// <summary>Preserves caller ownership for task instances supplied through the SDK registry.</summary>
    [Test]
    public async Task RegistryInstancesRemainCallerOwned()
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        using var orchestrator = new CallerOwnedOrchestrator();
        using var activity = new CallerOwnedActivity();
        await using (var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestrator("Caller", orchestrator);
            registry.AddActivity("CallerActivity", activity);
        }).Orchestrator<string, string>("Caller").StartAsync("value"))
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("value"));
        Assert.That(orchestrator.Disposed, Is.False);
        Assert.That(activity.Disposed, Is.False);
    }

    /// <summary>Identifies a caller-owned SDK orchestration instance.</summary>
    private sealed class CallerOwnedOrchestrator : TaskOrchestrator<string, string>, IDisposable
    {
        /// <summary>Gets whether the caller-owned task has been disposed.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskOrchestrationContext context, string input) => context.CallActivityAsync<string>("CallerActivity", input);

        /// <inheritdoc/>
        public void Dispose() => Disposed = true;
    }

    /// <summary>Identifies a caller-owned SDK activity instance.</summary>
    private sealed class CallerOwnedActivity : TaskActivity<string, string>, IDisposable
    {
        /// <summary>Gets whether the caller-owned task has been disposed.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult(input);

        /// <inheritdoc/>
        public void Dispose() => Disposed = true;
    }

    /// <summary>Identifies a service registered only in the SDK host.</summary>
    private sealed class HostOnlyService;
}
