using Microsoft.DurableTask;
using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.DependencyInjection;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Registers a Durable Task worker the way an application host does (for example 'AddDurableTaskWorker().AddTasks(...).UseDurableTaskScheduler(...)').</summary>
public static class WorkerHostRegistration
{
    /// <summary>Registers the application's orchestrations and activities.</summary>
    /// <param name="registry">The SDK registry.</param>
    public static void RegisterTasks(DurableTaskRegistry registry) => registry.AddOrchestrator<ScopedOrchestrator>().AddActivity<ScopedActivity>();

    /// <summary>Adds the application services, a Durable Task worker (with a probe backend) and an unrelated hosted service.</summary>
    /// <param name="services">The application services.</param>
    /// <param name="counter">The start counter owned by the test fixture.</param>
    /// <param name="workerNames">The worker names; defaults to the single default worker.</param>
    public static void Register(IServiceCollection services, HostedServiceCounter counter, params string[] workerNames)
    {
        services.AddSingleton(counter);
        services.AddScoped<ScopedProbe>();
        services.AddHostedService<CountingHostedService>();
        foreach (var name in workerNames.Length == 0 ? [string.Empty] : workerNames)
        {
            var builder = services.AddDurableTaskWorker(name).AddTasks(RegisterTasks);
            builder.BuildTarget = typeof(ProbeDurableWorker);
        }
    }
}
