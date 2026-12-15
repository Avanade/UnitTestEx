using Microsoft.DurableTask;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Prepares SDK registry configurations before the in-memory host starts, preserving version identities.</summary>
internal static class DurableTaskRegistryAdapter
{
    /// <summary>Runs the registry configuration against a prepared registry before the host starts, returning a non-failing callback that replays the prepared registrations into the SDK host's registry.</summary>
    /// <remarks>The pinned SDK host starts its listener before invoking the registry callback and does not stop it when that callback throws; preparing first means configuration failures occur before anything is started.
    /// The prepared orchestrator (and versioned activity) factories are UnitTestEx adapters or SDK function wrappers that do not use the worker service provider.</remarks>
    internal static Action<DurableTaskRegistry> Prepare(Action<DurableTaskRegistry> configure)
    {
        var prepared = new DurableTaskRegistry();
        configure(prepared);

        var activities = GetVersionedRegistrations(prepared, "ActivitiesByVersion", prepared.GetActivities(), "activity");
        var orchestrators = GetVersionedRegistrations(prepared, "OrchestratorsByVersion", prepared.GetOrchestrators(), "orchestrator");
        var entities = prepared.GetEntities().ToList();
        return registry =>
        {
            foreach (var (name, version, factory) in activities)
            {
                if (version is null)
                    registry.AddActivity(name, factory);
                else
                    registry.AddActivity(name, new TaskVersion(version), () => factory(EmptyServiceProvider.Instance));
            }

            foreach (var (name, version, factory) in orchestrators)
            {
                if (version is null)
                    registry.AddOrchestrator(name, () => factory(EmptyServiceProvider.Instance));
                else
                    registry.AddOrchestrator(name, new TaskVersion(version), () => factory(EmptyServiceProvider.Instance));
            }

            foreach (var item in entities)
                registry.AddEntity(item.Key, item.Value);
        };
    }

    /// <summary>Enumerates registrations with their version identity (<c>null</c> where unversioned) from the SDK's internal by-version map.</summary>
    /// <remarks>Where the map is not recognized, falls back to the public name-only enumeration and rejects same-name (i.e. versioned) registrations rather than silently changing them.</remarks>
    internal static List<(TaskName Name, string? Version, TFactory Factory)> GetVersionedRegistrations<TFactory>(DurableTaskRegistry registry, string propertyName, IEnumerable<KeyValuePair<TaskName, TFactory>> fallback, string kind)
    {
        if (TryReadVersionedRegistrations<TFactory>(registry, propertyName) is { } versioned)
            return versioned;

        var result = new List<(TaskName Name, string? Version, TFactory Factory)>();
        foreach (var item in fallback)
        {
            if (result.Any(r => r.Name.Name == item.Key.Name))
                throw new InvalidOperationException($"The {kind} '{item.Key.Name}' has multiple (versioned) registrations, but this UnitTestEx version could not read registration versions from Microsoft.DurableTask.Abstractions "
                    + $"{typeof(DurableTaskRegistry).Assembly.GetName().Version}; register the versions explicitly or use a UnitTestEx version supporting this SDK.");

            result.Add((item.Key, null, item.Value));
        }

        return result;
    }

    /// <summary>Reads the SDK's internal by-version registration map; returns <c>null</c> where its shape is not recognized.</summary>
    private static List<(TaskName Name, string? Version, TFactory Factory)>? TryReadVersionedRegistrations<TFactory>(DurableTaskRegistry registry, string propertyName)
    {
        if (typeof(DurableTaskRegistry).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(registry) is not System.Collections.IEnumerable entries)
            return null;

        var result = new List<(TaskName Name, string? Version, TFactory Factory)>();
        foreach (object entry in entries)
        {
            object? key = entry.GetType().GetProperty("Key")?.GetValue(entry);
            if (key?.GetType().GetProperty("Name")?.GetValue(key) is not string name || key.GetType().GetProperty("Version") is not { } versionProperty
                || entry.GetType().GetProperty("Value")?.GetValue(entry) is not TFactory factory)
                return null;

            string? version = versionProperty.GetValue(key) as string;
            result.Add((name, string.IsNullOrEmpty(version) ? null : version, factory));
        }

        // The SDK rejects an unversioned registration added after a versioned one of the same name, so replay unversioned first (stable otherwise).
        return [.. result.OrderBy(r => r.Version is not null)];
    }

    /// <summary>Provides no services to prepared factories that do not use the worker service provider.</summary>
    private sealed class EmptyServiceProvider : IServiceProvider
    {
        /// <summary>Gets the shared instance.</summary>
        internal static EmptyServiceProvider Instance { get; } = new();

        /// <inheritdoc/>
        public object? GetService(Type serviceType) => null;
    }
}
