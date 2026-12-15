using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Executes real activity logic using injected application services.</summary>
[DurableTask("ScopedWork")]
public sealed class ScopedActivity(ScopedProbe probe, ILogger<ScopedActivity> logger) : TaskActivity<string, string>
{
    /// <inheritdoc/>
    public override Task<string> RunAsync(TaskActivityContext context, string input)
    {
        if (probe.Disposed)
            throw new ObjectDisposedException(nameof(ScopedProbe));
        logger.LogInformation("Scoped work {Input} in {ScopeId}", input, probe.Id);
        if (input == "fail")
            throw new InvalidOperationException("Scoped activity rejected input.");
        return Task.FromResult($"{input}:{probe.Id}");
    }
}
