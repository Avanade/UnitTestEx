using System.Collections.Concurrent;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Records distinct activity/orchestration scope ownership and asynchronous disposal.</summary>
public sealed class ScopedProbe : IAsyncDisposable
{
    /// <summary>Gets the scoped identity.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Gets whether the scope has been disposed.</summary>
    public bool Disposed { get; private set; }

    /// <summary>Gets the instance identities observed by orchestration replays.</summary>
    public ConcurrentBag<Guid> Replays { get; } = [];

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
