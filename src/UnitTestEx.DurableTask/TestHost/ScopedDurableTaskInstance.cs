using Microsoft.Extensions.DependencyInjection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Owns an application scope and an SDK-factory-created task not owned by its provider.</summary>
internal sealed class ScopedDurableTaskInstance : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;
    private readonly IServiceProvider? _fallback;
    private List<object>? _superseded;
    private bool _owned;
    private object? _instance;
    private int _disposed;

    /// <summary>Creates a task through the SDK registration factory using an application scope, falling back to the optional SDK host invocation services for services the application does not provide.</summary>
    internal ScopedDurableTaskInstance(IServiceProvider services, IServiceProvider? fallback = null)
    {
        _scope = services.CreateAsyncScope();
        _fallback = fallback;
    }

    /// <summary>Resolves the task after its scope has been registered for asynchronous cleanup, including failed construction.</summary>
    internal void Initialize(Func<IServiceProvider, object> factory, bool ownsInstance)
    {
        var provider = new TrackingProvider(_scope.ServiceProvider, _fallback);
        _instance = factory(provider);
        _owned = ownsInstance && !provider.Resolved.Contains(_instance);
    }

    /// <summary>Replaces the task with a fresh instance from the retained scope; only owned tasks that need disposal are kept until teardown.</summary>
    internal void Renew(Func<IServiceProvider, object> factory, bool ownsInstance)
    {
        RetainForDisposal();

        _instance = null;
        _owned = false;
        Initialize(factory, ownsInstance);
    }

    /// <summary>Gets the scoped task instance.</summary>
    internal object Instance => _instance ?? throw new InvalidOperationException("The scoped Durable Task instance could not be initialized.");

    /// <summary>Retains the current task only if this wrapper owns its disposal.</summary>
    private void RetainForDisposal()
    {
        if (_owned && _instance is IDisposable or IAsyncDisposable)
            (_superseded ??= []).Add(_instance);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        List<Exception>? errors = null;
        RetainForDisposal();
        var superseded = _superseded;
        _superseded = null;
        _instance = null;

        for (int index = (superseded?.Count ?? 0) - 1; index >= 0; index--)
        {
            object instance = superseded![index];
            superseded.RemoveAt(index);
            try
            {
                if (instance is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else if (instance is IDisposable disposable)
                    disposable.Dispose();
            }
            catch (Exception error) { (errors ??= []).Add(error); }
        }

        try { await _scope.DisposeAsync().ConfigureAwait(false); }
        catch (Exception error) { (errors ??= []).Add(error); }

        if (errors?.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        else if (errors is not null)
            throw new AggregateException("Disposing Durable Task instances or their application scope failed.", errors);
    }

    /// <summary>Tracks provider-owned instances (including collection elements and keyed services) without resolving a service twice; services the application does not provide resolve from the optional fallback.</summary>
    private sealed class TrackingProvider(IServiceProvider inner, IServiceProvider? fallback) : IServiceProvider, IKeyedServiceProvider, IServiceProviderIsKeyedService
    {
        /// <summary>Gets the objects returned directly by the application provider.</summary>
        internal HashSet<object> Resolved { get; } = new(ReferenceEqualityComparer.Instance);

        /// <inheritdoc/>
        /// <remarks>Returns this tracking provider for <see cref="IServiceProvider"/>/<see cref="IKeyedServiceProvider"/> so that resolutions made through it remain tracked; with a fallback, also answers service-availability queries across both providers.</remarks>
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IServiceProvider) || serviceType == typeof(IKeyedServiceProvider))
                return this;

            if (fallback is not null && (serviceType == typeof(IServiceProviderIsService) || serviceType == typeof(IServiceProviderIsKeyedService)))
                return this;

            return Track(serviceType, Fallback(serviceType, inner.GetService(serviceType), () => fallback?.GetService(serviceType)));
        }

        /// <summary>Uses the fallback when the application provides no service, or only an empty <see cref="IEnumerable{T}"/> (which DI returns rather than <c>null</c> for unregistered collections).</summary>
        private object? Fallback(Type serviceType, object? service, Func<object?> resolveFallback)
        {
            if (fallback is null || (service is not null && !(IsEnumerable(serviceType) && service is System.Collections.IEnumerable items && IsEmpty(items))))
                return service;

            return resolveFallback() ?? service;
        }

        /// <summary>Determines whether an enumerable has no items and disposes its enumerator even if moving it throws.</summary>
        private static bool IsEmpty(System.Collections.IEnumerable items)
        {
            var enumerator = items.GetEnumerator();
            try { return !enumerator.MoveNext(); }
            finally { (enumerator as IDisposable)?.Dispose(); }
        }

        /// <summary>Determines whether the service type is an <see cref="IEnumerable{T}"/>.</summary>
        private static bool IsEnumerable(Type serviceType) => serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>);

        /// <inheritdoc/>
        public object? GetKeyedService(Type serviceType, object? serviceKey)
            => Track(serviceType, Fallback(serviceType, Keyed(inner).GetKeyedService(serviceType, serviceKey), () => (fallback as IKeyedServiceProvider)?.GetKeyedService(serviceType, serviceKey)));

        /// <inheritdoc/>
        public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
            => GetKeyedService(serviceType, serviceKey) ?? Track(serviceType, Keyed(inner).GetRequiredKeyedService(serviceType, serviceKey))!;

        /// <inheritdoc/>
        public bool IsService(Type serviceType) => IsService(inner, serviceType) || (fallback is not null && IsService(fallback, serviceType));

        /// <inheritdoc/>
        public bool IsKeyedService(Type serviceType, object? serviceKey) => IsKeyedService(inner, serviceType, serviceKey) || (fallback is not null && IsKeyedService(fallback, serviceType, serviceKey));

        /// <summary>Gets the application provider's keyed services.</summary>
        private static IKeyedServiceProvider Keyed(IServiceProvider provider)
            => provider as IKeyedServiceProvider ?? throw new InvalidOperationException("The application service provider does not support keyed services.");

        /// <summary>Determines whether a provider can resolve a service; a provider without the capability is assumed to (matching its unwrapped behavior).</summary>
        private static bool IsService(IServiceProvider provider, Type serviceType) => provider.GetService(typeof(IServiceProviderIsService)) is not IServiceProviderIsService check || check.IsService(serviceType);

        /// <summary>Determines whether a provider can resolve a keyed service; a provider without the capability is assumed to.</summary>
        private static bool IsKeyedService(IServiceProvider provider, Type serviceType, object? serviceKey)
            => provider.GetService(typeof(IServiceProviderIsKeyedService)) is not IServiceProviderIsKeyedService check || check.IsKeyedService(serviceType, serviceKey);

        /// <summary>Records a resolved service, and each element of a resolved <see cref="IEnumerable{T}"/>, as provider-owned.</summary>
        private object? Track(Type serviceType, object? service)
        {
            if (service is null)
                return null;

            Resolved.Add(service);
            if (IsEnumerable(serviceType) && service is System.Collections.IEnumerable items)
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
