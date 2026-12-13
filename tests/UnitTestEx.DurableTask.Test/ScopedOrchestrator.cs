using Microsoft.DurableTask;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Coordinates real and mocked activities, an external event and a short input-supplied timer.</summary>
[DurableTask("ScopedFlow")]
public sealed class ScopedOrchestrator(ScopedProbe probe) : TaskOrchestrator<FlowInput, string>
{
    private readonly Guid _instanceId = Guid.NewGuid();

    /// <inheritdoc/>
    public override async Task<string> RunAsync(TaskOrchestrationContext context, FlowInput input)
    {
        if (probe.Disposed)
            throw new ObjectDisposedException(nameof(ScopedProbe));
        probe.Replays.Add(_instanceId);
        var work = await Task.WhenAll(context.CallActivityAsync<string>("ScopedWork", input.Value), context.CallActivityAsync<string>("ScopedWork", input.Value));
        string mock = await context.CallActivityAsync<string>("MockWork", input.Value);
        context.SetCustomStatus("Waiting");
        using var cancellation = new CancellationTokenSource();
        Task<string> approval = context.WaitForExternalEvent<string>("Approval", cancellation.Token);
        Task timeout = context.CreateTimer(input.Timeout, cancellation.Token);
        bool approved = await Task.WhenAny(approval, timeout) == approval;
        cancellation.Cancel();
        return $"{work[0]}|{work[1]}|{mock}|{(approved ? await approval : "timeout")}";
    }
}
