using Microsoft.DurableTask;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Reflection;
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
        finally
        {
            release.TrySetResult();
            await run.DisposeAsync();
        }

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

    /// <summary>Each execution episode gets a fresh orchestrator (as the SDK creates one per episode), so instance state does not carry across replays; superseded owned instances are disposed with the run.</summary>
    [Test]
    public async Task RegistryOrchestratorIsFreshPerEpisode()
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        await using (var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestrator<EpisodeOrchestrator>("EpisodeFlow");
            registry.AddActivityFunc<string, string>("EpisodeEcho", (_, input) => input);
        }).Orchestrator<string, int>("EpisodeFlow").StartAsync("value"))
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput(1));

        Assert.That(EpisodeOrchestrator.Created, Is.GreaterThan(1), "The orchestration should have replayed across episodes.");
        Assert.That(EpisodeOrchestrator.Disposed, Is.EqualTo(EpisodeOrchestrator.Created));
    }

    /// <summary>Instances returned by user factory delegates (directly, or indirectly through a resolved holder service) remain caller-owned and are never disposed by UnitTestEx.</summary>
    [Test]
    public async Task DelegateFactoryActivitiesRemainCallerOwned()
    {
        var withProvider = new CountingActivity();
        var withoutProvider = new CountingActivity();
        var holder = new ActivityHolder(new CountingActivity());
        using var tester = GenericTester.Create<DurableEntryPoint>().ConfigureServices(services => services.AddSingleton(holder));
        await using (var run = await tester.DurableTask().ConfigureRegistry(registry =>
        {
            registry.AddOrchestratorFunc<string, string>("SharedFlow", async (context, input) =>
                $"{await context.CallActivityAsync<string>("WithProvider", input)}{await context.CallActivityAsync<string>("WithProvider", input)}{await context.CallActivityAsync<string>("WithoutProvider", input)}{await context.CallActivityAsync<string>("ViaHolder", input)}");
            registry.AddActivity("WithProvider", _ => withProvider);
            registry.AddActivity("WithoutProvider", withoutProvider);
            registry.AddActivity("ViaHolder", provider => provider.GetRequiredService<ActivityHolder>().Activity);
        }).Orchestrator<string, string>("SharedFlow").StartAsync("x"))
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("xxxx"));

        Assert.That(withProvider.DisposeCount + withoutProvider.DisposeCount + holder.Activity.DisposeCount, Is.Zero);
    }

    /// <summary>An activity whose instance was created before run disposal claimed it is rejected rather than executed while its scope is being disposed.</summary>
    [Test]
    public async Task ActivityClaimedByDisposalIsNotExecuted()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var assembly = typeof(DurableTaskTestHostFactory).Assembly;
        var runType = assembly.GetType("UnitTestEx.Azure.Functions.Durable.TestHost.DurableTaskDiscoveryRun", true)!;
        var run = (IAsyncDisposable)Activator.CreateInstance(runType, [services])!;
        var activity = new CountingActivity();
        Func<IServiceProvider, ITaskActivity> factory = _ => activity;
        var adapter = (ITaskActivity)Activator.CreateInstance(assembly.GetType("UnitTestEx.Azure.Functions.Durable.TestHost.RegistryDurableTaskActivity", true)!,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, [factory, run, true, null], null)!;

        Assert.That(adapter.InputType, Is.EqualTo(typeof(string)));
        await run.DisposeAsync();

        Assert.ThrowsAsync<ObjectDisposedException>(() => adapter.RunAsync(null!, "x"));
        Assert.That(activity.Runs, Is.Zero);
    }

    /// <summary>Rejects a new episode after disposal even if its registry adapter has a pending or cached instance.</summary>
    /// <param name="replay">Whether an earlier episode has already moved the task from pending metadata into the instance cache.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RegistryOrchestratorDoesNotResolveAfterDisposal(bool replay)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var assembly = typeof(DurableTaskTestHostFactory).Assembly;
        var run = (IAsyncDisposable)Activator.CreateInstance(assembly.GetType("UnitTestEx.Azure.Functions.Durable.TestHost.DurableTaskDiscoveryRun", true)!, [services])!;
        var registry = new DurableTaskRegistry();
        int executions = 0;
        Action<DurableTaskRegistry> configure = registrations => registrations.AddOrchestratorFunc<string>("Late", _ => { executions++; return "done"; });
        run.GetType().GetMethod("RegisterExplicit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(run, [registry, configure]);
        var factory = registry.GetOrchestrators().Single().Value;
        var orchestrator = factory(services);
        var context = new Moq.Mock<TaskOrchestrationContext>();
        context.SetupGet(value => value.InstanceId).Returns("late-instance");

        try
        {
            _ = orchestrator.InputType;
            if (replay)
                await orchestrator.RunAsync(context.Object, null);
        }
        finally { await run.DisposeAsync(); }

        Assert.ThrowsAsync<ObjectDisposedException>(async () => await factory(services).RunAsync(context.Object, null));
        Assert.That(executions, Is.EqualTo(replay ? 1 : 0));
    }

    /// <summary>Retains only disposable retired tasks and releases all retained tasks and the scope even when disposal throws.</summary>
    [Test]
    public async Task DisposalFailureDoesNotSkipOtherInstancesOrScope()
    {
        var services = new ServiceCollection().AddScoped<ScopeDisposalProbe>().BuildServiceProvider();
        await using (services)
        {
            var assembly = typeof(DurableTaskTestHostFactory).Assembly;
            Type instanceType = assembly.GetType("UnitTestEx.Azure.Functions.Durable.TestHost.ScopedDurableTaskInstance", true)!;
            var instance = Activator.CreateInstance(instanceType, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [services, null], null)!;
            var superseded = new DisposalProbeTask();
            var current = new DisposalProbeTask(throwOnDispose: true);
            var taskInstances = new Queue<object>([new object(), superseded, current]);
            ScopeDisposalProbe? scopeProbe = null;
            Func<IServiceProvider, object> factory = provider =>
            {
                scopeProbe = provider.GetRequiredService<ScopeDisposalProbe>();
                return taskInstances.Dequeue();
            };
            instanceType.GetMethod("Initialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(instance, [factory, true]);
            var renew = instanceType.GetMethod("Renew", BindingFlags.Instance | BindingFlags.NonPublic)!;
            renew.Invoke(instance, [factory, true]);
            renew.Invoke(instance, [factory, true]);
            var retained = instanceType.GetField("_superseded", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var beforeDisposal = ((System.Collections.IEnumerable)retained.GetValue(instance)!).Cast<object>().ToArray();

            var error = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await ((ValueTask)instanceType.GetMethod("DisposeAsync")!.Invoke(instance, null)!).AsTask());
            Assert.That(beforeDisposal, Is.EqualTo(new[] { superseded }));
            Assert.That(retained.GetValue(instance), Is.Null);
            Assert.That(instanceType.GetField("_instance", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance), Is.Null);
            Assert.That(error!.Message, Is.EqualTo("Task disposal failed."));
            Assert.That(current.Disposed, Is.True);
            Assert.That(superseded.Disposed, Is.True, "Cleanup must continue after the current instance throws.");
            Assert.That(scopeProbe!.Disposed, Is.True);
        }
    }

    /// <summary>Holds a caller-created activity, so a factory returning it resolves only the holder.</summary>
    /// <param name="Activity">The held activity.</param>
    private sealed record ActivityHolder(CountingActivity Activity);

    /// <summary>Records disposal of a dependency owned by the task's application scope.</summary>
    private sealed class ScopeDisposalProbe : IDisposable
    {
        /// <summary>Gets whether the application scope disposed this instance.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public void Dispose() => Disposed = true;
    }

    /// <summary>Throws on disposal when configured, allowing cleanup continuation to be asserted.</summary>
    private sealed class DisposalProbeTask(bool throwOnDispose = false) : IDisposable
    {
        /// <summary>Gets whether disposal was attempted.</summary>
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public void Dispose()
        {
            Disposed = true;
            if (throwOnDispose)
                throw new InvalidOperationException("Task disposal failed.");
        }
    }

    /// <summary>Counts creation and disposal while returning how many times this instance has run, which is 1 only when each episode is fresh.</summary>
    private sealed class EpisodeOrchestrator : TaskOrchestrator<string, int>, IDisposable
    {
        private int _runs;

        /// <summary>Initializes a new instance of the <see cref="EpisodeOrchestrator"/> class.</summary>
        public EpisodeOrchestrator() => Interlocked.Increment(ref _created);

        private static int _created;
        private static int _disposed;

        /// <summary>Gets the number of instances created.</summary>
        public static int Created => _created;

        /// <summary>Gets the number of instances disposed.</summary>
        public static int Disposed => _disposed;

        /// <inheritdoc/>
        public override async Task<int> RunAsync(TaskOrchestrationContext context, string input)
        {
            _runs++;
            await context.CallActivityAsync<string>("EpisodeEcho", input);
            await context.CallActivityAsync<string>("EpisodeEcho", input);
            return _runs;
        }

        /// <inheritdoc/>
        public void Dispose() => Interlocked.Increment(ref _disposed);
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

        /// <summary>Gets the number of times the task has run.</summary>
        public int Runs { get; private set; }

        /// <inheritdoc/>
        public override Task<string> RunAsync(TaskActivityContext context, string input)
        {
            Runs++;
            return Task.FromResult(input);
        }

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
