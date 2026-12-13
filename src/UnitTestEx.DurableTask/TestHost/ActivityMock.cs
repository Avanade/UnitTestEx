namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Creates activity mocks with an explicit matching strategy.</summary>
public static class ActivityMock
{
    /// <summary>Creates a mock that assigns responses by matching each activity input.</summary>
    /// <typeparam name="TInput">The activity input type.</typeparam>
    /// <typeparam name="TOutput">The activity output type.</typeparam>
    /// <param name="responses">The input-matched responses.</param>
    /// <returns>An input-matched mock.</returns>
    public static ActivityMock<TInput, TOutput> ByMatch<TInput, TOutput>(params ActivityResponse<TInput, TOutput>[] responses) => new(true, responses);

    /// <summary>Creates a mock that assigns responses by handler invocation order.</summary>
    /// <typeparam name="TInput">The activity input type.</typeparam>
    /// <typeparam name="TOutput">The activity output type.</typeparam>
    /// <param name="responses">The ordered responses.</param>
    /// <returns>An invocation-ordered mock.</returns>
    public static ActivityMock<TInput, TOutput> InOrder<TInput, TOutput>(params ActivityResponse<TInput, TOutput>[] responses) => new(false, responses);
}
