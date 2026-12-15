using Microsoft.DurableTask;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.Hosting;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Stands in for a real backend worker (for example the Durable Task Scheduler) built by 'AddDurableTaskWorker'; records when it would start processing.</summary>
public sealed class ProbeDurableWorker(string name, IDurableTaskFactory factory, HostedServiceCounter counter) : DurableTaskWorker(name, factory)
{
    /// <inheritdoc/>
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        counter.WorkerStarted();
        return Task.CompletedTask;
    }
}
