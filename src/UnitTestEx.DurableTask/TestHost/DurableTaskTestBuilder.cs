using Microsoft.DurableTask;
using Microsoft.DurableTask.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using UnitTestEx.Abstractions;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>
/// Builds an in-memory Durable Task orchestration test using the registered SDK host.
/// </summary>
/// <typeparam name="TEntryPoint">The compatibility application marker type.</typeparam>
/// <typeparam name="TSelf">The concrete application tester type.</typeparam>
public sealed class DurableTaskTestBuilder<TEntryPoint, TSelf> where TEntryPoint : class where TSelf : TesterBase<TSelf>
{
    private readonly TesterBase<TSelf> _tester;
    private readonly Action<DurableTaskRegistry> _configureRegistry;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly DurableTaskDiscovery? _discoveredActivities;

    /// <summary>Initializes a builder for an application tester and optional host configuration.</summary>
    /// <param name="tester">The owning application tester.</param>
    /// <param name="configureRegistry">The initial SDK registry configuration.</param>
    /// <param name="configureServices">The optional SDK host service configuration.</param>
    /// <param name="discoveredActivities">The validated activity methods from explicitly selected assemblies.</param>
    internal DurableTaskTestBuilder(TesterBase<TSelf> tester, Action<DurableTaskRegistry>? configureRegistry = null, Action<IServiceCollection>? configureServices = null,
        DurableTaskDiscovery? discoveredActivities = null)
    {
        _tester = tester ?? throw new ArgumentNullException(nameof(tester));
        _configureRegistry = configureRegistry ?? (static _ => { });
        _configureServices = configureServices;
        _discoveredActivities = discoveredActivities;
    }

    /// <summary>Discovers Durable activities and orchestrations only in the tester's application assembly.</summary>
    /// <returns>A builder with discovered handlers; explicit registrations take precedence.</returns>
    public DurableTaskTestBuilder<TEntryPoint, TSelf> WithSelfDiscovery() => WithSelfDiscovery(DurableTaskTesterExtensions.GetApplicationAssembly(_tester));

    /// <summary>Discovers Durable activities and orchestrations only in the specified marker type's assembly, without scanning referenced assemblies.</summary>
    /// <typeparam name="T">A type identifying the assembly to scan.</typeparam>
    /// <returns>A builder with the additional handlers; repeated discovery is idempotent and explicit registrations take precedence.</returns>
    /// <exception cref="InvalidOperationException">Two different discovered methods of the same kind have the same Function name.</exception>
    /// <exception cref="NotSupportedException">A discovered method has an unsupported signature.</exception>
    public DurableTaskTestBuilder<TEntryPoint, TSelf> WithSelfDiscovery<T>() => WithSelfDiscovery(typeof(T).Assembly);

    /// <summary>Scans a selected assembly and preserves the optional host-specific discovery adapter.</summary>
    private DurableTaskTestBuilder<TEntryPoint, TSelf> WithSelfDiscovery(Assembly assembly)
    {
        var discovery = _discoveredActivities?.Copy() ?? new DurableTaskDiscovery();
        discovery.Scan(assembly);
        return new DurableTaskTestBuilder<TEntryPoint, TSelf>(_tester, _configureRegistry, _configureServices, discovery);
    }

    /// <summary>Selects a registered or discovered class-based orchestration by SDK name.</summary>
    /// <typeparam name="TInput">The orchestration input type.</typeparam>
    /// <typeparam name="TOutput">The orchestration output type.</typeparam>
    /// <param name="name">The registry name to schedule.</param>
    /// <returns>A builder for overriding activities and starting the orchestration.</returns>
    public DurableTaskOrchestrationTestBuilder<TEntryPoint, TSelf, TInput, TOutput> Orchestrator<TInput, TOutput>(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(_tester, name, _configureRegistry, _configureServices, discoveredActivities: _discoveredActivities);
    }

    /// <summary>Selects a registered or discovered no-input orchestration by SDK name.</summary>
    /// <typeparam name="TOutput">The orchestration output type.</typeparam>
    /// <param name="name">The registry name to schedule.</param>
    /// <returns>A builder for registering handlers and starting without input.</returns>
    public DurableTaskNoInputOrchestrationTestBuilder<TEntryPoint, TSelf, TOutput> Orchestrator<TOutput>(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(_tester, name, _configureRegistry, _configureServices, discoveredActivities: _discoveredActivities);
    }

    /// <summary>
    /// Adds services to the in-memory Durable Task host's service collection.
    /// </summary>
    /// <param name="configureServices">The host service configuration callback.</param>
    /// <returns>A new builder with the additional host service configuration.</returns>
    public DurableTaskTestBuilder<TEntryPoint, TSelf> ConfigureHostServices(Action<IServiceCollection> configureServices)
    {
        ArgumentNullException.ThrowIfNull(configureServices);
        return new DurableTaskTestBuilder<TEntryPoint, TSelf>(_tester, _configureRegistry, Combine(_configureServices, configureServices), _discoveredActivities);
    }

    /// <summary>Configures explicit SDK registry entries before discovered handlers are registered.</summary>
    /// <param name="configureRegistry">The SDK registry configuration callback.</param>
    /// <returns>A new builder with the additional registry configuration.</returns>
    /// <remarks>Explicit registrations override discovered handlers with the same name.</remarks>
    public DurableTaskTestBuilder<TEntryPoint, TSelf> ConfigureRegistry(Action<DurableTaskRegistry> configureRegistry)
    {
        ArgumentNullException.ThrowIfNull(configureRegistry);
        return new DurableTaskTestBuilder<TEntryPoint, TSelf>(_tester, Append(_configureRegistry, configureRegistry), _configureServices, _discoveredActivities);
    }

    /// <summary>Configures explicit SDK registry entries by replaying the tester host's own worker task registrations (as added via <c>AddDurableTaskWorker(...).AddTasks(...)</c>).</summary>
    /// <param name="workerName">The worker name; defaults to the default (unnamed) worker.</param>
    /// <returns>A new builder with the additional registry configuration.</returns>
    /// <remarks>Equivalent to <see cref="ConfigureRegistry(Action{DurableTaskRegistry})"/> with the host's registration callback(s); these are explicit registrations and override discovered handlers with the same name.
    /// The host's worker hosted service is not required (and is typically removed via <c>UseDurableTask()</c>).</remarks>
    public DurableTaskTestBuilder<TEntryPoint, TSelf> ConfigureRegistryFromHost(string? workerName = null)
        => ConfigureRegistry(registry => DurableTaskHostWorkers.ApplyHostRegistry(_tester.Services, workerName, registry));

    /// <summary>Starts the SDK host without scheduling an orchestration.</summary>
    /// <returns>A disposable session exposing the client for a starter function and observation of its orchestrations.</returns>
    /// <remarks>Register handlers explicitly or opt into self-discovery before starting. The caller must dispose the session before its application tester.</remarks>
    public async Task<DurableTaskTestSession> StartHostAsync()
    {
        var discoveryRun = new DurableTaskDiscoveryRun(_tester.Services);
        DurableTaskTestHost? host = null;
        try
        {
            host = await DurableTaskTesterExtensions.StartHostCoreAsync(_tester, registry =>
            {
                discoveryRun.RegisterExplicit(registry, _configureRegistry);
                discoveryRun.Register(registry, _discoveredActivities);
            }, _configureServices).ConfigureAwait(false);

            discoveryRun.SetHost(host);
            return new DurableTaskTestSession(_tester, host, discoveryRun);
        }
        catch
        {
            try { if (host is not null) await host.DisposeAsync().ConfigureAwait(false); }
            finally { await discoveryRun.DisposeAsync().ConfigureAwait(false); }

            throw;
        }
    }

    /// <summary>
    /// Registers a function-based orchestration delegate for this test.
    /// </summary>
    /// <typeparam name="TInput">The orchestration input type.</typeparam>
    /// <typeparam name="TOutput">The orchestration output type.</typeparam>
    /// <param name="name">The orchestration name.</param>
    /// <param name="orchestrator">The orchestration delegate, typically calling the real function method.</param>
    /// <returns>A typed builder for registering handlers and starting the orchestration.</returns>
    public DurableTaskOrchestrationTestBuilder<TEntryPoint, TSelf, TInput, TOutput> Orchestrator<TInput, TOutput>(string name, Func<TaskOrchestrationContext, TInput, Task<TOutput>> orchestrator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(orchestrator);

        return new DurableTaskOrchestrationTestBuilder<TEntryPoint, TSelf, TInput, TOutput>(_tester, name,
            Append(_configureRegistry, registry => registry.AddOrchestratorFuncWithTimerDiagnostics(name, orchestrator)), _configureServices, discoveredActivities: _discoveredActivities);
    }

    /// <summary>
    /// Registers a typed orchestration instance using the SDK host and managed timer diagnostics.
    /// </summary>
    /// <remarks>The caller constructs and owns the instance and its dependencies, which must remain alive until the test run is disposed. The same instance is used during replay and continuation.</remarks>
    /// <typeparam name="TInput">The orchestration input type.</typeparam>
    /// <typeparam name="TOutput">The orchestration output type.</typeparam>
    /// <param name="name">The orchestration name.</param>
    /// <param name="orchestrator">The typed orchestration instance, optionally constructed using application services.</param>
    /// <returns>A typed builder for registering handlers and starting the orchestration.</returns>
    public DurableTaskOrchestrationTestBuilder<TEntryPoint, TSelf, TInput, TOutput> Orchestrator<TInput, TOutput>(string name, TaskOrchestrator<TInput, TOutput> orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Orchestrator<TInput, TOutput>(name, orchestrator.RunAsync);
    }

    /// <summary>
    /// Registers a no-input orchestration delegate for this test.
    /// </summary>
    /// <typeparam name="TOutput">The orchestration output type.</typeparam>
    /// <param name="name">The orchestration name.</param>
    /// <param name="orchestrator">The orchestration delegate, typically calling the real function method.</param>
    /// <returns>A builder for registering handlers and starting the orchestration without input.</returns>
    public DurableTaskNoInputOrchestrationTestBuilder<TEntryPoint, TSelf, TOutput> Orchestrator<TOutput>(string name, Func<TaskOrchestrationContext, Task<TOutput>> orchestrator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(orchestrator);

        return new DurableTaskNoInputOrchestrationTestBuilder<TEntryPoint, TSelf, TOutput>(_tester, name,
            Append(_configureRegistry, registry => registry.AddOrchestratorFuncWithTimerDiagnostics(name, orchestrator)), _configureServices, discoveredActivities: _discoveredActivities);
    }

    /// <summary>Returns a registry callback that applies an additional registration after existing registrations.</summary>
    private static Action<DurableTaskRegistry> Append(Action<DurableTaskRegistry> existing, Action<DurableTaskRegistry> next)
        => registry =>
        {
            existing(registry);
            next(registry);
        };

    /// <summary>Returns a service callback that applies an additional configuration after existing configurations.</summary>
    private static Action<IServiceCollection> Combine(Action<IServiceCollection>? existing, Action<IServiceCollection> next)
        => services =>
        {
            existing?.Invoke(services);
            next(services);
        };
}
