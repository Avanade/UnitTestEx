namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Creates scripted activity responses.</summary>
public static class ActivityResponse
{
    /// <summary>Creates a response selected by its input matcher.</summary>
    /// <typeparam name="TInput">The activity input type.</typeparam>
    /// <typeparam name="TOutput">The activity output type.</typeparam>
    /// <param name="matches">The input matcher.</param>
    /// <param name="createOutput">The output factory.</param>
    /// <returns>An input-matched response plan.</returns>
    public static ActivityResponse<TInput, TOutput> Match<TInput, TOutput>(Func<TInput, bool> matches, Func<TInput, TOutput> createOutput) => new(matches ?? throw new ArgumentNullException(nameof(matches)), createOutput);

    /// <summary>Creates a response selected by its position in the invocation sequence.</summary>
    /// <typeparam name="TInput">The activity input type.</typeparam>
    /// <typeparam name="TOutput">The activity output type.</typeparam>
    /// <param name="createOutput">The output factory.</param>
    /// <returns>An invocation-ordered response plan.</returns>
    public static ActivityResponse<TInput, TOutput> Next<TInput, TOutput>(Func<TInput, TOutput> createOutput) => new(null, createOutput);
}
