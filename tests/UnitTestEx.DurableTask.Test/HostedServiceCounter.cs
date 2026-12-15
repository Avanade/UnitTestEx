namespace UnitTestEx.DurableTask.Test;

/// <summary>Records hosted-service and Durable Task worker starts across the lifetime of a tester (survives host resets).</summary>
public sealed class HostedServiceCounter
{
    private int _hostedStarts;
    private int _workerStarts;

    /// <summary>Gets the number of unrelated hosted-service starts.</summary>
    public int HostedStarts => Volatile.Read(ref _hostedStarts);

    /// <summary>Gets the number of Durable Task worker starts.</summary>
    public int WorkerStarts => Volatile.Read(ref _workerStarts);

    /// <summary>Records an unrelated hosted-service start.</summary>
    public void HostedStarted() => Interlocked.Increment(ref _hostedStarts);

    /// <summary>Records a Durable Task worker start.</summary>
    public void WorkerStarted() => Interlocked.Increment(ref _workerStarts);
}
