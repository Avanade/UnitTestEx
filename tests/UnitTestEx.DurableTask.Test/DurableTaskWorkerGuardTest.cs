using Microsoft.DurableTask;
using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using UnitTestEx.AspNetCore;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Verifies the guard against an application's real Durable Task worker running alongside the in-memory host.</summary>
[TestFixture]
public sealed class DurableTaskWorkerGuardTest
{
    /// <summary>Creates an API tester whose application registers the specified workers.</summary>
    private static ApiTester<Api.Program> CreateTester(HostedServiceCounter counter, params string[] workerNames)
        => ApiTester.Create<Api.Program>().UseAdditionalConfiguration([new("SpecialKey", "VerySpecialValue")]).ConfigureServices(services => WorkerHostRegistration.Register(services, counter, workerNames));

    /// <summary>Without 'UseDurableTask()' the builder and host entry points fail with guidance, and a late call cannot fix an already started host.</summary>
    [Test]
    public void UnmanagedWorkerFails()
    {
        var counter = new HostedServiceCounter();
        using var test = CreateTester(counter);

        var ex = Assert.Throws<InvalidOperationException>(() => test.DurableTask());
        Assert.That(ex!.Message, Does.Contain("UseDurableTask()").And.Contain("'<default>'"));
        Assert.ThrowsAsync<InvalidOperationException>(() => test.StartDurableTaskTestHostAsync(WorkerHostRegistration.RegisterTasks));
        Assert.That(() => counter.WorkerStarts, Is.EqualTo(1).After(5000, 10), "The real worker started, which is why the guard exists.");

        var late = Assert.Throws<InvalidOperationException>(() => test.UseDurableTask());
        Assert.That(late!.Message, Does.Contain("before the tester's host is built"));
    }

    /// <summary>Explicitly keeping the worker acknowledges it and permits in-memory testing.</summary>
    [Test]
    public void AcknowledgedWorkerIsKept()
    {
        var counter = new HostedServiceCounter();
        using var test = CreateTester(counter).UseDurableTask(removeWorkers: false);

        Assert.That(test.DurableTask(), Is.Not.Null);
        Assert.That(() => counter.WorkerStarts, Is.EqualTo(1).After(5000, 10));
    }

    /// <summary>A worker registered by a service configuration queued after 'UseDurableTask()' is still removed.</summary>
    [Test]
    public void WorkerRegisteredAfterUseIsRemoved()
    {
        var counter = new HostedServiceCounter();
        using var test = ApiTester.Create<Api.Program>().UseAdditionalConfiguration([new("SpecialKey", "VerySpecialValue")]).UseDurableTask()
            .ConfigureServices(services => WorkerHostRegistration.Register(services, counter));

        Assert.That(test.DurableTask(), Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(test.Services.GetServices<IHostedService>().OfType<ProbeDurableWorker>(), Is.Empty);
            Assert.That(counter.WorkerStarts, Is.Zero);
            Assert.That(counter.HostedStarts, Is.EqualTo(1));
        });
    }

    /// <summary>A retained builder revalidates on start, so a worker added after it was created (resetting the host) fails rather than running alongside the in-memory host.</summary>
    [Test]
    public void RetainedBuilderRevalidatesOnStart()
    {
        using var test = GenericTester.Create<DurableEntryPoint>();
        var builder = test.DurableTask().Orchestrator<FlowInput, string>("ScopedFlow");
        test.ConfigureServices(services => WorkerHostRegistration.Register(services, new HostedServiceCounter()));

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => builder.StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(50))));
        Assert.That(ex!.Message, Does.Contain("UseDurableTask()"));
    }

    /// <summary>Worker options without an actual worker hosted service (options-only, or the worker descriptor already removed by the application) are not treated as an unmanaged worker.</summary>
    /// <param name="registerWorker">Whether to register (and then remove) a real worker rather than only configuring its options.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void WorkerOptionsWithoutHostedServicePass(bool registerWorker)
    {
        using var test = GenericTester.Create<DurableEntryPoint>().ConfigureServices(services =>
        {
            if (registerWorker)
            {
                services.AddDurableTaskWorker();
                foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                    services.Remove(descriptor);
            }
            else
                services.Configure<DurableTaskWorkerOptions>(_ => { });
        });

        Assert.That(test.DurableTask(), Is.Not.Null);
        Assert.DoesNotThrowAsync(async () => await (await test.StartDurableTaskTestHostAsync(WorkerHostRegistration.RegisterTasks)).DisposeAsync());
    }

    /// <summary>Registry configuration failures occur before the in-memory host starts, so no SDK listener is left running.</summary>
    [Test]
    public void RegistryFailureDoesNotStartHost()
    {
        using var test = GenericTester.Create<DurableEntryPoint>();
        bool started = false;
        var builder = test.DurableTask().ConfigureHostServices(_ => started = true).ConfigureRegistryFromHost();

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => builder.Orchestrator<FlowInput, string>("ScopedFlow").StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(50))));
        Assert.That(ex!.Message, Does.Contain("no Durable Task registry configuration"));
        Assert.ThrowsAsync<InvalidOperationException>(() => builder.StartHostAsync());
        Assert.ThrowsAsync<ArgumentException>(() => test.StartDurableTaskTestHostAsync(registry => registry.AddActivityFunc("Duplicate", _ => { }).AddActivityFunc("Duplicate", _ => { }), _ => started = true));
        Assert.That(started, Is.False, "The in-memory host must not be started when its registry configuration fails.");
    }

    /// <summary>Host registry replay follows the standard named options pipeline: dependency-configured registrations apply only to their worker name, validation runs, and a name without registrations fails.</summary>
    [Test]
    public async Task HostRegistryUsesNamedOptionsPipeline()
    {
        using var test = GenericTester.Create<DurableEntryPoint>().ConfigureServices(services => services.AddOptions<DurableTaskRegistry>("orders")
            .Configure<IServiceProvider>((registry, _) => registry.AddOrchestratorFunc<string, string>("NamedFlow", (context, input) => $"named:{input}")));

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => test.DurableTask().ConfigureRegistryFromHost("billing").StartHostAsync());
        Assert.That(ex!.Message, Does.Contain("'billing'"));

        await using (var run = await test.DurableTask().ConfigureRegistryFromHost("orders").Orchestrator<string, string>("NamedFlow").StartAsync("x"))
            await run.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("named:x"));

        test.ConfigureServices(services => services.AddOptions<DurableTaskRegistry>("orders").Validate(_ => false, "Invalid orders registry."));
        var invalid = Assert.ThrowsAsync<OptionsValidationException>(() => test.DurableTask().ConfigureRegistryFromHost("orders").StartHostAsync());
        Assert.That(invalid!.Message, Does.Contain("Invalid orders registry."));
    }

    /// <summary>All named workers are removed while unrelated hosted services remain.</summary>
    [Test]
    public void NamedWorkersAreRemoved()
    {
        var counter = new HostedServiceCounter();
        using var test = CreateTester(counter, "orders", "billing").UseDurableTask();

        Assert.That(test.DurableTask(), Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(test.Services.GetServices<IHostedService>().OfType<CountingHostedService>().Count(), Is.EqualTo(1));
            Assert.That(counter.WorkerStarts, Is.Zero);
            Assert.That(counter.HostedStarts, Is.EqualTo(1));
        });
    }

    /// <summary>A host without a worker needs no 'UseDurableTask()'; replaying a missing host registry fails clearly.</summary>
    [Test]
    public void NoWorkerNeedsNoUse()
    {
        using var test = GenericTester.Create<DurableEntryPoint>();
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => test.DurableTask().ConfigureRegistryFromHost().Orchestrator<FlowInput, string>("ScopedFlow").StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(50))));
        Assert.That(ex!.Message, Does.Contain("no Durable Task registry configuration"));
    }
}
