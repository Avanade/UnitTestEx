using Microsoft.DurableTask;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Tests application-scope ownership for registry and discovered activity factories.</summary>
[TestFixture]
public sealed class ActivityOwnershipTest
{
    /// <summary>Leaves an executing activity's scope to the invocation when the run is disposed first.</summary>
    [Test]
    public async Task RunDisposalDoesNotDisposeExecutingActivity()
    {
        var probes = new List<ScopedProbe>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var tester = GenericTester.Create<DurableEntryPoint>();
        var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestratorFunc<string, string>("BlockedFlow", (context, input) => context.CallActivityAsync<string>("Blocked", input));
            registry.AddActivity("Blocked", provider => new BlockedActivity(provider.GetRequiredService<ScopedProbe>(), probes, started, release, completed));
        }).Orchestrator<string, string>("BlockedFlow").StartAsync("value");

        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await run.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(probes.Single().Disposed, Is.False, "Run disposal must not dispose an executing activity's scope.");
        }
        finally { release.TrySetResult(); }

        Assert.That(await completed.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.False, "The activity observed a disposed scope while executing.");
        await tester.EventuallyAsync(_ => Task.FromResult(probes.Single().Disposed), disposed => disposed, TimeSpan.FromSeconds(5));
    }

    /// <summary>Releases a failed activity construction's scope as part of the failed attempt.</summary>
    [Test]
    public async Task FailedActivityConstructionReleasesScope()
    {
        var probes = new List<ScopedProbe>();
        using var tester = GenericTester.Create<DurableEntryPoint>();
        await using var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestratorFunc<string, string>("FailingFlow", (context, input) => context.CallActivityAsync<string>("FailsToConstruct", input));
            registry.AddActivity("FailsToConstruct", provider =>
            {
                var probe = provider.GetRequiredService<ScopedProbe>();
                lock (probes) probes.Add(probe);
                throw new InvalidOperationException("Activity construction failed.");
            });
        }).Orchestrator<string, string>("FailingFlow").StartAsync("value");

        await tester.EventuallyAsync(_ => Task.FromResult(probes.Count), count => count > 0, TimeSpan.FromSeconds(5));
        await tester.EventuallyAsync(_ => Task.FromResult(probes.ToArray().All(probe => probe.Disposed)), disposed => disposed, TimeSpan.FromSeconds(5));
    }

    /// <summary>Treats tasks resolved through a DI collection (directly, or via a resolved <see cref="IServiceProvider"/>) as provider-owned rather than disposing them again.</summary>
    /// <param name="singleton">Whether the application registers the task as a singleton rather than scoped.</param>
    /// <param name="viaServiceProvider">Whether the factory resolves through <c>GetRequiredService&lt;IServiceProvider&gt;()</c>.</param>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task CollectionResolvedActivityRemainsProviderOwned(bool singleton, bool viaServiceProvider)
    {
        var activities = new List<CountingActivity>();
        using var tester = GenericTester.Create<DurableEntryPoint>();
        tester.ConfigureServices(services =>
        {
            Func<IServiceProvider, ITaskActivity> create = _ => { var activity = new CountingActivity(); lock (activities) activities.Add(activity); return activity; };
            if (singleton)
                services.AddSingleton(create);
            else
                services.AddScoped(create);
        });

        await using (var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestratorFunc<string, string>("CollectedFlow", (context, input) => context.CallActivityAsync<string>("Collected", input));
            registry.AddActivity("Collected", provider => (viaServiceProvider ? provider.GetRequiredService<IServiceProvider>() : provider).GetServices<ITaskActivity>().Single());
        }).Orchestrator<string, string>("CollectedFlow").StartAsync("value"))
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("value"));

        Assert.That(activities, Is.Not.Empty);
        Assert.That(activities.Select(activity => activity.DisposeCount), singleton ? Is.All.EqualTo(0) : Is.All.EqualTo(1));
    }

    /// <summary>Resolves keyed services for registry factories and type-registered activities.</summary>
    [Test]
    public async Task KeyedServicesResolveThroughScopedFactories()
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        tester.ConfigureServices(services => services.AddKeyedScoped<ScopedProbe>("keyed"));
        await using var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestratorFunc<string, string>("KeyedFlow", async (context, input) =>
                $"{await context.CallActivityAsync<string>("KeyedFactory", input)}|{await context.CallActivityAsync<string>(nameof(KeyedConstructorActivity), input)}");
            registry.AddActivity("KeyedFactory", provider => new KeyedFactoryActivity(provider.GetRequiredKeyedService<ScopedProbe>("keyed")));
            registry.AddActivity<KeyedConstructorActivity>();
        }).Orchestrator<string, string>("KeyedFlow").StartAsync("value");

        await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("factory:value|constructor:value"));
    }

    /// <summary>Blocks until released, recording whether its scoped dependency was disposed underneath it.</summary>
    private sealed class BlockedActivity(ScopedProbe probe, List<ScopedProbe> probes, TaskCompletionSource started, TaskCompletionSource release, TaskCompletionSource<bool> completed) : TaskActivity<string, string>
    {
        /// <inheritdoc/>
        public override async Task<string> RunAsync(TaskActivityContext context, string input)
        {
            lock (probes) probes.Add(probe);
            started.TrySetResult();
            await release.Task;
            completed.TrySetResult(probe.Disposed);
            return input;
        }
    }

    /// <summary>Counts disposal so that duplicate or premature disposal is observable.</summary>
    private sealed class CountingActivity : TaskActivity<string, string>, IDisposable
    {
        /// <summary>Gets the number of times the task has been disposed.</summary>
        public int DisposeCount { get; private set; }

        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult(input);

        /// <inheritdoc/>
        public void Dispose() => DisposeCount++;
    }

    /// <summary>Uses a keyed service supplied by a registry factory.</summary>
    private sealed class KeyedFactoryActivity(ScopedProbe probe) : TaskActivity<string, string>
    {
        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult(probe.Disposed ? "disposed" : $"factory:{input}");
    }

    /// <summary>Uses a keyed constructor dependency resolved by activator construction.</summary>
    private sealed class KeyedConstructorActivity([FromKeyedServices("keyed")] ScopedProbe probe) : TaskActivity<string, string>
    {
        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult(probe.Disposed ? "disposed" : $"constructor:{input}");
    }
}
