using Microsoft.DurableTask;
using Microsoft.DurableTask.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using UnitTestEx.Abstractions;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Provides host-neutral in-memory Durable Task testing for all application testers.</summary>
public static class DurableTaskTesterExtensions
{
    /// <summary>Configures the tester's host for in-memory Durable Task testing by removing only the application's own Durable Task worker hosted service(s) when the host is built.</summary>
    /// <typeparam name="TSelf">The concrete tester type.</typeparam>
    /// <param name="tester">The owning tester.</param>
    /// <param name="removeWorkers"><c>true</c> to remove the 'AddDurableTaskWorker' hosted service(s) (all names); <c>false</c> to explicitly keep them (acknowledging they may connect to a real backend).</param>
    /// <returns>The <typeparamref name="TSelf"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Invoke during the fixture's one-time set-up, before the host is built. Other <see cref="Microsoft.Extensions.Hosting.IHostedService"/> registrations are unaffected. Repeated calls are no-ops; the host is never reset.
    /// <para>Required by <see cref="DurableTask{TSelf}(TesterBase{TSelf})"/> when the host registers a Durable Task worker.</para></remarks>
    /// <exception cref="InvalidOperationException">The host was already built without <c>UseDurableTask()</c>, or a repeated call conflicts.</exception>
    public static TSelf UseDurableTask<TSelf>(this TesterBase<TSelf> tester, bool removeWorkers = true) where TSelf : TesterBase<TSelf>
    {
        DurableTaskHostWorkers.Use(tester, removeWorkers);
        return (TSelf)tester;
    }

    /// <summary>Creates a fluent Durable Task builder using the tester's application services and captured logging.</summary>
    /// <typeparam name="TSelf">The concrete tester type.</typeparam>
    /// <param name="tester">The owning tester.</param>
    /// <returns>The immutable Durable Task builder.</returns>
    /// <exception cref="InvalidOperationException">The host registers a Durable Task worker without <see cref="UseDurableTask{TSelf}(TesterBase{TSelf}, bool)"/>.</exception>
    public static DurableTaskTestBuilder<TSelf, TSelf> DurableTask<TSelf>(this TesterBase<TSelf> tester) where TSelf : TesterBase<TSelf>
    {
        ArgumentNullException.ThrowIfNull(tester);
        DurableTaskHostWorkers.EnsureNoUnmanagedWorker(tester);
        return new(tester);
    }

    /// <summary>Starts the SDK host with tester-scoped class registrations and captured logging.</summary>
    /// <typeparam name="TSelf">The concrete tester type.</typeparam>
    /// <param name="tester">The owning tester.</param>
    /// <param name="configure">The SDK registry configuration, including application registration callbacks.</param>
    /// <param name="configureServices">Optional configuration for the separate SDK host service collection.</param>
    /// <returns>The started SDK host; the caller owns its lifetime.</returns>
    /// <exception cref="InvalidOperationException">The host registers a Durable Task worker without <see cref="UseDurableTask{TSelf}(TesterBase{TSelf}, bool)"/>.</exception>
    public static Task<DurableTaskTestHost> StartDurableTaskTestHostAsync<TSelf>(this TesterBase<TSelf> tester, Action<DurableTaskRegistry> configure, Action<IServiceCollection>? configureServices = null)
        where TSelf : TesterBase<TSelf>
    {
        ArgumentNullException.ThrowIfNull(tester);
        ArgumentNullException.ThrowIfNull(configure);
        DurableTaskHostWorkers.EnsureNoUnmanagedWorker(tester);
        return StartTestHostAsync(tester, configure, configureServices);
    }

    /// <summary>Starts the SDK host with tester-scoped class registrations once the arguments and application worker have been validated.</summary>
    private static async Task<DurableTaskTestHost> StartTestHostAsync(TesterBase tester, Action<DurableTaskRegistry> configure, Action<IServiceCollection>? configureServices)
    {
        var lifetime = new DurableTaskDiscoveryRun(tester.Services);

        DurableTaskTestHost? host = null;
        try
        {
            host = await StartHostCoreAsync(tester, registry => lifetime.RegisterExplicit(registry, configure), services =>
            {
                configureServices?.Invoke(services);
                services.AddSingleton(_ => lifetime);
            }).ConfigureAwait(false);

            _ = host.Services.GetRequiredService<DurableTaskDiscoveryRun>();
            lifetime.SetHost(host);
            return host;
        }
        catch
        {
            try { if (host is not null) await host.DisposeAsync().ConfigureAwait(false); }
            finally { await lifetime.DisposeAsync().ConfigureAwait(false); }
            throw;
        }
    }

    /// <summary>Starts a host whose caller already owns the application task scopes, on a free port (see <see cref="DurableTaskTestHostFactory"/>).</summary>
    /// <remarks>Revalidates the worker guard against the tester's current host, as a retained builder may start after the host was reset (e.g. by a later 'ConfigureServices'); the registry is prepared before the host starts so configuration failures cannot leak a started listener.</remarks>
    internal static Task<DurableTaskTestHost> StartHostCoreAsync(TesterBase tester, Action<DurableTaskRegistry> configure, Action<IServiceCollection>? configureServices = null)
    {
        DurableTaskHostWorkers.EnsureNoUnmanagedWorker(tester);
        var prepared = DurableTaskRegistryAdapter.Prepare(configure);
        return DurableTaskTestHostFactory.StartAsync(prepared, new DurableTaskTestHostOptions { LoggerFactory = tester.Services.GetRequiredService<ILoggerFactory>(), ConfigureServices = configureServices });
    }

    /// <summary>Finds the application marker from the tester's entry-point-aware base, without scanning referenced assemblies.</summary>
    internal static Assembly GetApplicationAssembly(TesterBase tester)
    {
        for (Type? type = tester.GetType(); type is not null; type = type.BaseType)
        {
            if (!type.IsGenericType)
                continue;

            Type definition = type.GetGenericTypeDefinition();
            if (definition.GetGenericArguments()[0].Name == "TEntryPoint")
                return type.GetGenericArguments()[0].Assembly;
        }
        throw new InvalidOperationException("This tester has no application entry-point type; use WithSelfDiscovery<TMarker>() to select an assembly explicitly.");
    }
}
