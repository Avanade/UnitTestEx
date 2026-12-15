using Microsoft.DurableTask;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Shares an SDK factory registration's task metadata and replay-owned instances.</summary>
internal sealed class RegistryDurableTaskOrchestrator(Func<IServiceProvider, ITaskOrchestrator> factory, DurableTaskDiscoveryRun lifetime, bool ownsInstance = true)
{
    private readonly Dictionary<string, ScopedDurableTaskInstance> _instances = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private ScopedDurableTaskInstance? _pending;
    private Type? _inputType;
    private Type? _outputType;

    /// <summary>Gets input/output metadata from the first application instance without creating an extra probe instance.</summary>
    private void Initialize()
    {
        if (_inputType is not null)
            return;

        _pending = lifetime.CreateInstance(provider => factory(provider), ownsInstance);
        var task = (ITaskOrchestrator)_pending.Instance;
        _inputType = task.InputType;
        _outputType = task.OutputType;
    }

    /// <summary>Creates the adapter used by the SDK for each orchestration execution.</summary>
    internal ITaskOrchestrator Create() => new Adapter(this);

    /// <summary>Gets a fresh task for each execution episode (as the SDK does), resolved from the application scope retained across replay and continuation for the instance identifier.</summary>
    private ITaskOrchestrator GetInstance(string instanceId)
    {
        lock (_sync)
            return lifetime.ResolveOrchestrator(() => ResolveInstance(instanceId));
    }

    /// <summary>Resolves or renews the task while both the adapter and the discovery run are locked.</summary>
    private ITaskOrchestrator ResolveInstance(string instanceId)
    {
        Initialize();

        if (!_instances.TryGetValue(instanceId, out var instance))
        {
            instance = _pending ?? lifetime.CreateInstance(provider => factory(provider), ownsInstance);
            _pending = null;
            _instances.Add(instanceId, instance);
        }
        else
            instance.Renew(provider => factory(provider), ownsInstance);

        return (ITaskOrchestrator)instance.Instance;
    }

    /// <summary>Adapts an SDK factory to its replay-owned task.</summary>
    private sealed class Adapter(RegistryDurableTaskOrchestrator owner) : ITaskOrchestrator
    {
        /// <inheritdoc/>
        public Type InputType { get { lock (owner._sync) { owner.Initialize(); return owner._inputType!; } } }

        /// <inheritdoc/>
        public Type OutputType { get { lock (owner._sync) { owner.Initialize(); return owner._outputType!; } } }

        /// <inheritdoc/>
        public Task<object?> RunAsync(TaskOrchestrationContext context, object? input)
            => owner.GetInstance(context.InstanceId).RunAsync(new DurableTaskRegistryExtensions.WallClockTimerDiagnosticContext(context), input);
    }
}
