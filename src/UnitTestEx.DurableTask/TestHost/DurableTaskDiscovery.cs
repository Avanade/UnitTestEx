using Microsoft.DurableTask;
using Microsoft.DurableTask.Testing;
using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Runtime.ExceptionServices;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Holds validated discovery results shared by immutable builder copies.</summary>
internal sealed class DurableTaskDiscovery
{
    /// <summary>Gets or sets optional host-specific method discovery.</summary>
    internal Action<Assembly, DurableTaskDiscovery>? AdditionalDiscovery { get; init; }

    /// <summary>Gets discovered activities.</summary>
    internal Dictionary<string, IDurableTaskActivityDiscovery> Activities { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets discovered orchestration methods.</summary>
    internal Dictionary<string, IDurableTaskOrchestratorDiscovery> Orchestrators { get; } = new(StringComparer.Ordinal);

    /// <summary>Scans only the selected assembly for Durable Task classes and optional host-specific methods.</summary>
    internal void Scan(Assembly assembly)
    {
        foreach (Type type in assembly.GetTypes())
        {
            if (type.IsInterface)
                continue;

            bool activity = typeof(ITaskActivity).IsAssignableFrom(type);
            bool orchestration = typeof(ITaskOrchestrator).IsAssignableFrom(type);
            if (!activity && !orchestration)
                continue;

            if (type.IsAbstract || type.ContainsGenericParameters)
                throw new NotSupportedException($"Discovered Durable Task type '{type.FullName}' must be concrete and closed; abstract and open generic types cannot be registered.");

            if (activity && orchestration)
                throw new NotSupportedException($"Discovered Durable Task type '{type.FullName}' cannot be both an activity and an orchestrator.");

            string name = type.GetCustomAttribute<DurableTaskAttribute>()?.Name ?? type.Name;
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (activity)
                AddActivity(name, new ClassDurableTaskActivity(type));
            else
                AddOrchestrator(name, new ClassDurableTaskOrchestrator(type));
        }
        AdditionalDiscovery?.Invoke(assembly, this);
    }

    /// <summary>Adds a discovered activity and rejects conflicting names.</summary>
    internal void AddActivity(string name, IDurableTaskActivityDiscovery activity)
    {
        if (Activities.TryGetValue(name, out var existing))
        {
            if (existing.Member == activity.Member)
                return;

            throw new InvalidOperationException($"Discovered activity name '{name}' is used by both '{DescribeMember(existing.Member)}' and '{DescribeMember(activity.Member)}'.");
        }
        Activities.Add(name, activity);
    }

    /// <summary>Adds a discovered orchestration and rejects conflicting names.</summary>
    internal void AddOrchestrator(string name, IDurableTaskOrchestratorDiscovery orchestrator)
    {
        if (Orchestrators.TryGetValue(name, out var existing))
        {
            if (existing.Member == orchestrator.Member)
                return;

            throw new InvalidOperationException($"Discovered orchestration name '{name}' is used by both '{DescribeMember(existing.Member)}' and '{DescribeMember(orchestrator.Member)}'.");
        }
        Orchestrators.Add(name, orchestrator);
    }

    /// <summary>Creates a copy for a further assembly scan.</summary>
    internal DurableTaskDiscovery Copy()
    {
        var result = new DurableTaskDiscovery { AdditionalDiscovery = AdditionalDiscovery };
        foreach (var item in Activities)
            result.Activities.Add(item.Key, item.Value);

        foreach (var item in Orchestrators)
            result.Orchestrators.Add(item.Key, item.Value);

        return result;
    }

    /// <summary>Formats a task class or Functions method identity for clear duplicate-name diagnostics.</summary>
    private static string DescribeMember(MemberInfo member) => member is Type type ? type.FullName ?? type.Name : $"{member.DeclaringType?.FullName}.{member.Name}";
}

/// <summary>Owns discovered orchestration instances and their application scope until the SDK host is stopped.</summary>
internal sealed class DurableTaskDiscoveryRun(IServiceProvider applicationServices) : IAsyncDisposable
{
    private readonly Dictionary<(Type Type, string InstanceId), (object? Instance, AsyncServiceScope Scope, bool Owned)> _instances = [];
    private readonly object _sync = new();
    private DataConverter? _converter;
    private readonly HashSet<ScopedDurableTaskInstance> _factoryInstances = [];
    private readonly HashSet<ScopedDurableTaskInstance> _activeInstances = [];
    private readonly List<Task> _pendingDisposals = [];

    /// <summary>Creates and tracks an SDK-factory task in an application scope; a failed construction releases its scope immediately.</summary>
    internal ScopedDurableTaskInstance CreateInstance(Func<IServiceProvider, object> factory, bool ownsInstance = true)
    {
        lock (_sync)
        {
            var instance = new ScopedDurableTaskInstance(applicationServices);
            _factoryInstances.Add(instance);
            try
            {
                instance.Initialize(factory, ownsInstance);
                return instance;
            }
            catch
            {
                _factoryInstances.Remove(instance);
                var disposal = instance.DisposeAsync();
                if (!disposal.IsCompletedSuccessfully)
                    _pendingDisposals.Add(disposal.AsTask());

                throw;
            }
        }
    }

    /// <summary>Marks an activity instance as executing so that run disposal leaves its release to the invocation itself.</summary>
    internal void BeginInvocation(ScopedDurableTaskInstance instance)
    {
        lock (_sync)
        {
            if (_factoryInstances.Remove(instance))
                _activeInstances.Add(instance);
        }
    }

    /// <summary>Releases an activity instance immediately after its invocation.</summary>
    internal async ValueTask ReleaseInstanceAsync(ScopedDurableTaskInstance instance)
    {
        try { await instance.DisposeAsync().ConfigureAwait(false); }
        finally
        {
            lock (_sync)
            {
                _factoryInstances.Remove(instance);
                _activeInstances.Remove(instance);
            }
        }
    }

    /// <summary>Reuses an application's SDK registry callback while binding all factories to tester scopes.</summary>
    /// <remarks>Version identities are preserved: the SDK's public enumerations drop them, so its internal by-version maps are read where recognized.</remarks>
    internal void RegisterExplicit(DurableTaskRegistry registry, Action<DurableTaskRegistry> configure)
    {
        var configured = new DurableTaskRegistry();
        configure(configured);
        foreach (var (name, version, factory) in GetVersionedRegistrations(configured, "ActivitiesByVersion", configured.GetActivities(), "activity"))
        {
            bool owned = GetSdkRegistrationTarget(factory)?.GetType().GetField("activity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is null;
            if (version is null)
                registry.AddActivity(name, _ => new RegistryDurableTaskActivity(factory, this, owned));
            else
                registry.AddActivity(name, new TaskVersion(version), () => new RegistryDurableTaskActivity(factory, this, owned));
        }

        foreach (var (name, version, sdkFactory) in GetVersionedRegistrations(configured, "OrchestratorsByVersion", configured.GetOrchestrators(), "orchestrator"))
        {
            Type? type = GetSdkOrchestratorType(sdkFactory);
            Func<IServiceProvider, ITaskOrchestrator> factory = type is not null ? provider => (ITaskOrchestrator)ActivatorUtilities.GetServiceOrCreateInstance(provider, type)
                : GetSdkRegistrationTarget(sdkFactory) is null ? sdkFactory : UnadaptedSdkFactory(name, sdkFactory);

            bool owned = GetSdkRegistrationTarget(sdkFactory)?.GetType().GetField("orchestrator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is null;
            var orchestrator = new RegistryDurableTaskOrchestrator(factory, this, owned);
            if (version is null)
                registry.AddOrchestrator(name, () => orchestrator.Create());
            else
                registry.AddOrchestrator(name, new TaskVersion(version), () => orchestrator.Create());
        }

        foreach (var item in configured.GetEntities())
            registry.AddEntity(item.Key, item.Value);
    }

    /// <summary>Enumerates registrations with their version identity (<c>null</c> where unversioned) from the SDK's internal by-version map.</summary>
    /// <remarks>Where the map is not recognized, falls back to the public name-only enumeration and rejects same-name (i.e. versioned) registrations rather than silently changing them.</remarks>
    private static List<(TaskName Name, string? Version, TFactory Factory)> GetVersionedRegistrations<TFactory>(DurableTaskRegistry registry, string propertyName, IEnumerable<KeyValuePair<TaskName, TFactory>> fallback, string kind)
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

    /// <summary>Reads the SDK's default type registration without invoking its parameterless-only factory.</summary>
    /// <remarks>The SDK exposes factories, not registered types. Inspect only its own known factory/type captures; user factories remain untouched.</remarks>
    private static Type? GetSdkOrchestratorType(Func<IServiceProvider, ITaskOrchestrator> factory)
    {
        object? target = GetSdkRegistrationTarget(factory);
        return target?.GetType().GetField("type", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(target) is Type type
            && typeof(ITaskOrchestrator).IsAssignableFrom(type) ? type : null;
    }

    /// <summary>Wraps an SDK-created orchestrator registration whose type could not be recovered, so a parameterless-construction failure explains the SDK incompatibility rather than surfacing an obscure <see cref="MissingMethodException"/>.</summary>
    private static Func<IServiceProvider, ITaskOrchestrator> UnadaptedSdkFactory(TaskName name, Func<IServiceProvider, ITaskOrchestrator> factory) => provider =>
    {
        try
        {
            return factory(provider);
        }
        catch (MissingMethodException ex)
        {
            throw new InvalidOperationException($"Orchestrator '{name}' is registered by type, but this UnitTestEx version could not adapt the registration of Microsoft.DurableTask.Abstractions {typeof(DurableTaskRegistry).Assembly.GetName().Version} "
                + "to construct it with dependency injection. Use WithSelfDiscovery(), register an explicit factory, or use a UnitTestEx version supporting this SDK.", ex);
        }
    };

    /// <summary>Unwraps only the pinned SDK's registry captures, never inspecting custom user-factory targets.</summary>
    private static object? GetSdkRegistrationTarget(Delegate factory)
    {
        object? target = factory.Target;
        while (target?.GetType().DeclaringType == typeof(DurableTaskRegistry))
        {
            if (target.GetType().GetField("factory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(target) is not Delegate inner)
                return target;

            target = inner.Target;
        }
        return null;
    }

    /// <summary>Captures the actual configured worker converter before scheduling any orchestration.</summary>
    internal void SetHost(DurableTaskTestHost host) => _converter = host.Services.GetRequiredService<IOptions<DurableTaskWorkerOptions>>().Value.DataConverter;

    /// <summary>Registers discoveries except those already supplied explicitly.</summary>
    internal void Register(DurableTaskRegistry registry, DurableTaskDiscovery? discovery)
    {
        if (discovery is null)
            return;

        var explicitActivities = registry.GetActivities().Select(item => item.Key.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var item in discovery.Activities)
        {
            if (!explicitActivities.Contains(item.Key))
                registry.AddActivity(item.Key, _ => item.Value.Bind(applicationServices, this));
        }

        var explicitNames = registry.GetOrchestrators().Select(item => item.Key.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var item in discovery.Orchestrators)
        {
            if (explicitNames.Contains(item.Key))
                continue;

            var adapter = item.Value.Bind(context => GetInstance(item.Value, context.InstanceId), () => _converter ?? throw new InvalidOperationException("The Durable Task host converter is not initialized."), this);
            registry.AddOrchestrator(item.Key, adapter);
        }
    }

    /// <summary>Resolves each discovered instance lazily and keeps it alive for all replays until run disposal.</summary>
    private object? GetInstance(IDurableTaskOrchestratorDiscovery orchestration, string instanceId)
    {
        if (orchestration.InstanceType is null)
            return null;
        lock (_sync)
        {
            Type type = orchestration.InstanceType;
            var key = (type, instanceId);
            if (_instances.TryGetValue(key, out var existing))
                return existing.Instance ?? throw new InvalidOperationException($"Could not create discovered orchestration '{type.FullName}' for '{instanceId}'.");

            var scope = applicationServices.CreateAsyncScope();
            _instances.Add(key, (null, scope, false));

            object? instance = scope.ServiceProvider.GetService(type);
            bool owned = instance is null;
            instance ??= ActivatorUtilities.CreateInstance(scope.ServiceProvider, type);
            _instances[key] = (instance, scope, owned);
            return instance;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Activities still executing when the SDK host stops are not disposed here; each invocation releases its own scope when it completes.</remarks>
    public async ValueTask DisposeAsync()
    {
        List<Exception>? errors = null;
        ScopedDurableTaskInstance[] idle;
        Task[] pending;
        lock (_sync)
        {
            idle = [.. _factoryInstances];
            _factoryInstances.Clear();
            pending = [.. _pendingDisposals];
            _pendingDisposals.Clear();
        }

        foreach (var task in pending)
        {
            try { await task.ConfigureAwait(false); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }

        foreach (var instance in Enumerable.Reverse(idle))
        {
            try { await instance.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }

        foreach (var item in _instances.Values.Reverse())
        {
            try
            {
                if (item.Owned && item.Instance is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else if (item.Owned && item.Instance is IDisposable disposable)
                    disposable.Dispose();
            }
            catch (Exception error) { (errors ??= []).Add(error); }

            try { await item.Scope.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }

        if (errors?.Count == 1)
            ExceptionDispatchInfo.Capture(errors[0]).Throw();

        if (errors?.Count > 1)
            throw new AggregateException("Disposing discovered orchestration instances or scopes failed.", errors);
    }
}
