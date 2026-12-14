using Microsoft.DurableTask;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Routes an explicit SDK activity factory through an async application invocation scope.</summary>
internal sealed class RegistryDurableTaskActivity(Func<IServiceProvider, ITaskActivity> factory, DurableTaskDiscoveryRun lifetime, bool ownsInstance = true) : ITaskActivity
{
    private ScopedDurableTaskInstance? _instance;

    /// <summary>Gets the lazily created invocation instance, also used for SDK type metadata.</summary>
    private ScopedDurableTaskInstance Instance => _instance ??= lifetime.CreateInstance(provider => factory(provider), ownsInstance);

    /// <inheritdoc/>
    public Type InputType => ((ITaskActivity)Instance.Instance).InputType;

    /// <inheritdoc/>
    public Type OutputType => ((ITaskActivity)Instance.Instance).OutputType;

    /// <inheritdoc/>
    public async Task<object?> RunAsync(TaskActivityContext context, object? input)
    {
        var instance = Instance;
        lifetime.BeginInvocation(instance);

        try { return await ((ITaskActivity)instance.Instance).RunAsync(context, input).ConfigureAwait(false); }
        finally
        {
            _instance = null;
            await lifetime.ReleaseInstanceAsync(instance).ConfigureAwait(false);
        }
    }
}
