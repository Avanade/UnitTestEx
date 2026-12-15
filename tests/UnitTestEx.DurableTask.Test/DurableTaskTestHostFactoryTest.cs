using Microsoft.DurableTask.Testing;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Verifies the upstream host is started on free ports rather than its random, unchecked port.</summary>
[TestFixture]
public sealed class DurableTaskTestHostFactoryTest
{
    /// <summary>Many concurrently started hosts each bind a distinct assigned port.</summary>
    [Test]
    public async Task ParallelStartsUseDistinctFreePorts()
    {
        var options = Enumerable.Range(0, 20).Select(_ => new DurableTaskTestHostOptions()).ToArray();
        var starts = options.Select(o => DurableTaskTestHostFactory.StartAsync(registry => registry.AddOrchestratorFunc<string>("Noop", _ => "ok"), o)).ToArray();
        try
        {
            await Task.WhenAll(starts);
            Assert.That(options.Select(o => o.Port), Is.All.Not.Null);
            Assert.That(options.Select(o => o.Port), Is.Unique);
        }
        finally
        {
            foreach (var start in starts.Where(s => s.IsCompletedSuccessfully))
                await start.Result.DisposeAsync();
        }
    }

    /// <summary>A failing registry configuration fails before the upstream host (and its listener) is started.</summary>
    [Test]
    public void RegistryFailureDoesNotStartHost()
    {
        bool started = false;
        var options = new DurableTaskTestHostOptions { ConfigureServices = _ => started = true };

        Assert.ThrowsAsync<ArgumentException>(() => DurableTaskTestHostFactory.StartAsync(registry => registry.AddActivityFunc("Duplicate", _ => { }).AddActivityFunc("Duplicate", _ => { }), options));
        Assert.That(started, Is.False, "The upstream host must not be started when its registry configuration fails.");
    }

    /// <summary>A failing host service configuration fails before the upstream host binds its port, so no listener is left running.</summary>
    [Test]
    public void ServiceConfigurationFailureDoesNotLeakListener()
    {
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var options = new DurableTaskTestHostOptions { Port = port, ConfigureServices = _ => throw new InvalidOperationException("Host services failed.") };
        Assert.ThrowsAsync<InvalidOperationException>(() => DurableTaskTestHostFactory.StartAsync(registry => registry.AddOrchestratorFunc<string>("Noop", _ => "ok"), options));

        using var rebind = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        Assert.DoesNotThrow(rebind.Start, "The upstream host's listener was left bound after a failed start.");
        rebind.Stop();
    }
}
