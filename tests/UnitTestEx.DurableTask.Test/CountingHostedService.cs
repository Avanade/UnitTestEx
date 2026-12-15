using Microsoft.Extensions.Hosting;

namespace UnitTestEx.DurableTask.Test;

/// <summary>An unrelated application hosted service (for example an outbox relay) that must continue to run.</summary>
public sealed class CountingHostedService(HostedServiceCounter counter) : IHostedService
{
    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        counter.HostedStarted();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
