using Microsoft.Extensions.DependencyInjection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Owns an application scope and an SDK-factory-created task not owned by its provider.</summary>
internal sealed class ScopedDurableTaskInstance : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;
    private bool _owned;
    private object? _instance;
    private int _disposed;

    /// <summary>Creates a task through the SDK registration factory using an application scope.</summary>
    internal ScopedDurableTaskInstance(IServiceProvider services) => _scope = services.CreateAsyncScope();

    /// <summary>Resolves the task after its scope has been registered for asynchronous cleanup, including failed construction.</summary>
    internal void Initialize(Func<IServiceProvider, object> factory, bool ownsInstance)
    {
        var provider = new TrackingProvider(_scope.ServiceProvider);
        _instance = factory(provider);
        _owned = ownsInstance && !provider.Resolved.Contains(_instance);
    }

    /// <summary>Gets the scoped task instance.</summary>
    internal object Instance => _instance ?? throw new InvalidOperationException("The scoped Durable Task instance could not be initialized.");

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        try
        {
            if (_owned && _instance is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);

            else if (_owned && _instance is IDisposable disposable)
                disposable.Dispose();
        }
        finally { await _scope.DisposeAsync().ConfigureAwait(false); }
    }

    /// <summary>Tracks provider-owned instances (including collection elements and keyed services) without resolving a service twice.</summary>
    private sealed class TrackingProvider(IServiceProvider inner) : IServiceProvider, IKeyedServiceProvider
    {
        /// <summary>Gets the objects returned directly by the application provider.</summary>
        internal HashSet<object> Resolved { get; } = new(ReferenceEqualityComparer.Instance);

        /// <inheritdoc/>
        /// <remarks>Returns this tracking provider for <see cref="IServiceProvider"/>/<see cref="IKeyedServiceProvider"/> so that resolutions made through it remain tracked.</remarks>
        public object? GetService(Type serviceType) => serviceType == typeof(IServiceProvider) || serviceType == typeof(IKeyedServiceProvider) ? this : Track(serviceType, inner.GetService(serviceType));

        /// <inheritdoc/>
        public object? GetKeyedService(Type serviceType, object? serviceKey)
            => Track(serviceType, (inner as IKeyedServiceProvider ?? throw new InvalidOperationException("The application service provider does not support keyed services.")).GetKeyedService(serviceType, serviceKey));

        /// <inheritdoc/>
        public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
            => Track(serviceType, (inner as IKeyedServiceProvider ?? throw new InvalidOperationException("The application service provider does not support keyed services.")).GetRequiredKeyedService(serviceType, serviceKey))!;

        /// <summary>Records a resolved service, and each element of a resolved <see cref="IEnumerable{T}"/>, as provider-owned.</summary>
        private object? Track(Type serviceType, object? service)
        {
            if (service is null)
                return null;

            Resolved.Add(service);
            if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>) && service is System.Collections.IEnumerable items)
            {
                foreach (object? item in items)
                {
                    if (item is not null)
                        Resolved.Add(item);
                }
            }

            return service;
        }
    }
}
