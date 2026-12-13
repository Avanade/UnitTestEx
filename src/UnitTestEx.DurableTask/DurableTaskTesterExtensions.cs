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
    /// <summary>Creates a fluent Durable Task builder using the tester's application services and captured logging.</summary>
    /// <typeparam name="TSelf">The concrete tester type.</typeparam>
    /// <param name="tester">The owning tester.</param>
    /// <returns>The immutable Durable Task builder.</returns>
    public static DurableTaskTestBuilder<TSelf, TSelf> DurableTask<TSelf>(this TesterBase<TSelf> tester) where TSelf : TesterBase<TSelf>
    {
        ArgumentNullException.ThrowIfNull(tester);
        return new(tester);
    }

    /// <summary>Starts the SDK host with tester-scoped class registrations and captured logging.</summary>
    /// <typeparam name="TSelf">The concrete tester type.</typeparam>
    /// <param name="tester">The owning tester.</param>
    /// <param name="configure">The SDK registry configuration, including application registration callbacks.</param>
    /// <param name="configureServices">Optional configuration for the separate SDK host service collection.</param>
    /// <returns>The started SDK host; the caller owns its lifetime.</returns>
    public static async Task<DurableTaskTestHost> StartDurableTaskTestHostAsync<TSelf>(this TesterBase<TSelf> tester, Action<DurableTaskRegistry> configure, Action<IServiceCollection>? configureServices = null)
        where TSelf : TesterBase<TSelf>
    {
        ArgumentNullException.ThrowIfNull(tester);
        ArgumentNullException.ThrowIfNull(configure);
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

    /// <summary>Starts a host whose caller already owns the application task scopes.</summary>
    internal static Task<DurableTaskTestHost> StartHostCoreAsync(TesterBase tester, Action<DurableTaskRegistry> configure, Action<IServiceCollection>? configureServices = null)
    {
        return DurableTaskTestHost.StartAsync(configure, new DurableTaskTestHostOptions
        {
            LoggerFactory = tester.Services.GetRequiredService<ILoggerFactory>(),
            ConfigureServices = configureServices
        });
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
