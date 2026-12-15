using Microsoft.DurableTask;
using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Reflection;
using UnitTestEx.Abstractions;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Manages the application host's own Durable Task worker registrations for in-memory testing.</summary>
internal static class DurableTaskHostWorkers
{
    /// <summary>The pinned SDK's shared worker hosted-service factory method, captured from a reference registration.</summary>
    private static readonly Lazy<MethodInfo?> _workerFactoryMethod = new(() =>
    {
        var services = new ServiceCollection();
        services.AddDurableTaskWorker();
        return services.Where(d => d.ServiceType == typeof(IHostedService) && !d.IsKeyedService).Select(d => d.ImplementationFactory?.Method).SingleOrDefault();
    });

    /// <summary>Gets the pinned SDK's worker hosted-service factory method.</summary>
    /// <exception cref="InvalidOperationException">The SDK registration shape is no longer recognized.</exception>
    internal static MethodInfo WorkerFactoryMethod => _workerFactoryMethod.Value
        ?? throw new InvalidOperationException("The Microsoft.DurableTask.Worker 'AddDurableTaskWorker' hosted-service registration is no longer recognized; the Durable Task worker cannot be safely removed.");

    /// <summary>Determines whether a descriptor is a Durable Task worker hosted service registered by 'AddDurableTaskWorker'.</summary>
    internal static bool IsWorkerDescriptor(ServiceDescriptor descriptor)
        => descriptor.ServiceType == typeof(IHostedService) && !descriptor.IsKeyedService && descriptor.ImplementationFactory?.Method == WorkerFactoryMethod;

    /// <summary>Queues the idempotent worker removal (or acknowledgement) for when the tester's host is built, after all other service configurations regardless of call order.</summary>
    internal static void Use<TSelf>(TesterBase<TSelf> tester, bool removeWorkers) where TSelf : TesterBase<TSelf>
    {
        ArgumentNullException.ThrowIfNull(tester);
        if (removeWorkers)
            _ = WorkerFactoryMethod;

        if (tester.IsHostInstantiated)
        {
            var existing = tester.Services.GetService<DurableTaskWorkerSuppression>()
                ?? throw new InvalidOperationException("UseDurableTask() must be invoked before the tester's host is built (for example in the fixture's one-time set-up, before any test or set-up accesses the host); the host is never reset implicitly. "
                    + "Move the call earlier, or explicitly ResetHost() first.");

            EnsureConsistent(existing, removeWorkers);
            return;
        }

        tester.ConfigureServicesLast(services =>
        {
            var existing = services.FirstOrDefault(d => d.ServiceType == typeof(DurableTaskWorkerSuppression))?.ImplementationInstance as DurableTaskWorkerSuppression;
            if (existing is not null)
            {
                EnsureConsistent(existing, removeWorkers);
                return;
            }

            int removed = 0;
            if (removeWorkers)
            {
                for (int i = services.Count - 1; i >= 0; i--)
                {
                    if (IsWorkerDescriptor(services[i]))
                    {
                        services.RemoveAt(i);
                        removed++;
                    }
                }
            }

            services.AddSingleton(new DurableTaskWorkerSuppression(removeWorkers, removed));
        });
    }

    /// <summary>Verifies a repeated call does not request a different worker treatment.</summary>
    private static void EnsureConsistent(DurableTaskWorkerSuppression existing, bool removeWorkers)
    {
        if (existing.RemoveWorkers != removeWorkers)
            throw new InvalidOperationException($"UseDurableTask() was already applied with removeWorkers: {existing.RemoveWorkers.ToString().ToLowerInvariant()}; a conflicting repeated call is not supported.");
    }

    /// <summary>Fails when the application host registers a real Durable Task worker hosted service that was neither removed nor acknowledged via 'UseDurableTask()'.</summary>
    /// <remarks>Detection uses the final service descriptors captured when the host was built (not resolving hosted services); worker option names are used for diagnostics only.</remarks>
    internal static void EnsureNoUnmanagedWorker(TesterBase tester)
    {
        var services = tester.Services;
        if (services.GetService<DurableTaskWorkerSuppression>() is not null)
            return;

        var names = GetWorkerNames(services);
        bool hasWorker = tester.ServiceDescriptors is { } descriptors && _workerFactoryMethod.Value is { } factory
            ? descriptors.Any(d => d.ServiceType == typeof(IHostedService) && !d.IsKeyedService && d.ImplementationFactory?.Method == factory)
            : names.Count > 0;

        if (!hasWorker)
            return;

        string described = names.Count == 0 ? string.Empty : $" ({string.Join(", ", names.Select(n => $"'{(n.Length == 0 ? "<default>" : n)}'"))})";
        throw new InvalidOperationException($"The tester's host registers a Durable Task worker{described} which may connect to a real backend. "
            + "Invoke 'UseDurableTask()' during the fixture's one-time set-up (before the host is built) to remove the worker hosted service(s) only; or 'UseDurableTask(removeWorkers: false)' to explicitly keep them.");
    }

    /// <summary>Gets the configured worker names from the side-effect-free named worker options registrations.</summary>
    private static List<string> GetWorkerNames(IServiceProvider services)
    {
        var names = new List<string>();
        foreach (var configure in services.GetServices<IConfigureOptions<DurableTaskWorkerOptions>>())
        {
            string? name = configure switch
            {
                ConfigureNamedOptions<DurableTaskWorkerOptions, IServiceProvider> c => c.Name,
                ConfigureNamedOptions<DurableTaskWorkerOptions> c => c.Name,
                _ => Options.DefaultName
            };

            name ??= Options.DefaultName;
            if (!names.Contains(name))
                names.Add(name);
        }

        return names;
    }

    /// <summary>Applies the application host's named worker task registrations to the registry using the standard options pipeline (named configure, post-configure and validation), as the worker itself resolves them.</summary>
    internal static void ApplyHostRegistry(IServiceProvider services, string? workerName, DurableTaskRegistry registry)
    {
        string name = workerName ?? Options.DefaultName;
        int before = CountRegistrations(registry);
        new TargetRegistryOptionsFactory(registry, services.GetServices<IConfigureOptions<DurableTaskRegistry>>(), services.GetServices<IPostConfigureOptions<DurableTaskRegistry>>(),
            services.GetServices<IValidateOptions<DurableTaskRegistry>>()).Create(name);

        if (CountRegistrations(registry) == before)
            throw new InvalidOperationException($"The tester's host has no Durable Task registry configuration for worker '{(name.Length == 0 ? "<default>" : name)}'; register tasks with 'AddDurableTaskWorker(...).AddTasks(...)' or use ConfigureRegistry(...).");
    }

    /// <summary>Counts the registry's orchestrator, activity and entity registrations.</summary>
    private static int CountRegistrations(DurableTaskRegistry registry) => registry.GetOrchestrators().Count() + registry.GetActivities().Count() + registry.GetEntities().Count();

    /// <summary>Runs the standard options pipeline against an existing registry rather than a new instance.</summary>
    private sealed class TargetRegistryOptionsFactory(DurableTaskRegistry target, IEnumerable<IConfigureOptions<DurableTaskRegistry>> setups, IEnumerable<IPostConfigureOptions<DurableTaskRegistry>> postConfigures,
        IEnumerable<IValidateOptions<DurableTaskRegistry>> validations) : OptionsFactory<DurableTaskRegistry>(setups, postConfigures, validations)
    {
        /// <inheritdoc/>
        protected override DurableTaskRegistry CreateInstance(string name) => target;
    }
}

/// <summary>Records that 'UseDurableTask()' was applied to the tester's host.</summary>
/// <param name="RemoveWorkers">Indicates whether the worker hosted services were removed.</param>
/// <param name="RemovedCount">The number of worker hosted services removed.</param>
internal sealed record DurableTaskWorkerSuppression(bool RemoveWorkers, int RemovedCount);
