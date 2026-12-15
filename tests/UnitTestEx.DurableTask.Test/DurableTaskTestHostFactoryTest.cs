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

    /// <summary>Configures the actual SDK worker service collection without a dry run on an empty collection.</summary>
    [Test]
    public async Task ConfiguresHostServicesOnceOnSdkCollection()
    {
        var serviceCounts = new List<int>();
        var options = new DurableTaskTestHostOptions { ConfigureServices = services => serviceCounts.Add(services.Count) };
        await using var host = await DurableTaskTestHostFactory.StartAsync(registry => registry.AddOrchestratorFunc<string>("Noop", _ => "ok"), options);

        Assert.That(serviceCounts, Has.Count.EqualTo(1));
        Assert.That(serviceCounts[0], Is.GreaterThan(0));
    }
}
