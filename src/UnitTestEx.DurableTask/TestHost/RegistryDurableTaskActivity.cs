using Microsoft.DurableTask;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Routes an explicit SDK activity factory through an async application invocation scope, falling back to the SDK host's invocation services (as without UnitTestEx) for services the application does not provide.</summary>
internal sealed class RegistryDurableTaskActivity(Func<IServiceProvider, ITaskActivity> factory, DurableTaskDiscoveryRun lifetime, bool ownsInstance = true, IServiceProvider? hostServices = null) : ITaskActivity
{
    private ScopedDurableTaskInstance? _instance;

    /// <summary>Gets the lazily created invocation instance, also used for SDK type metadata.</summary>
    private ScopedDurableTaskInstance Instance => _instance ??= lifetime.CreateInstance(provider => factory(provider), ownsInstance, hostServices);

    /// <inheritdoc/>
    public Type InputType => ((ITaskActivity)Instance.Instance).InputType;

    /// <inheritdoc/>
    public Type OutputType => ((ITaskActivity)Instance.Instance).OutputType;

    /// <inheritdoc/>
    public async Task<object?> RunAsync(TaskActivityContext context, object? input)
    {
        var instance = Instance;
        _instance = null;
        if (!lifetime.BeginInvocation(instance))
            throw new ObjectDisposedException(nameof(DurableTaskDiscoveryRun), "The Durable Task test run was disposed before the activity could execute.");

        try { return await ((ITaskActivity)instance.Instance).RunAsync(context, input).ConfigureAwait(false); }
        finally { await lifetime.ReleaseInstanceAsync(instance).ConfigureAwait(false); }
    }
}
