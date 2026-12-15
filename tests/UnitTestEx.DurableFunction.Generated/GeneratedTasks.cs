using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;

namespace UnitTestEx.DurableFunction.Generated;

/// <summary>A scoped application service resolved by the class-based activity's constructor.</summary>
public sealed class GreetingService
{
    /// <summary>Gets the unique scope identity used to verify per-invocation resolution.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Creates a greeting.</summary>
    /// <param name="name">The name to greet.</param>
    /// <returns>The greeting.</returns>
    public string Greet(string name) => $"Hello {name}";
}

/// <summary>A class-based orchestrator (wrapped by the Durable Task source generator) that calls the class-based and function-based activities.</summary>
[DurableTask(nameof(GreetingOrchestrator))]
public sealed class GreetingOrchestrator : TaskOrchestrator<string, string>
{
    /// <inheritdoc/>
    public override async Task<string> RunAsync(TaskOrchestrationContext context, string input)
    {
        string greeting = await context.CallActivityAsync<string>(nameof(GreetActivity), input);
        return await context.CallActivityAsync<string>(nameof(GeneratedFunctions.ShoutActivity), greeting);
    }
}

/// <summary>A class-based activity (wrapped by the Durable Task source generator) with a scoped constructor dependency.</summary>
/// <param name="greeting">The scoped greeting service.</param>
[DurableTask(nameof(GreetActivity))]
public sealed class GreetActivity(GreetingService greeting) : TaskActivity<string, string>
{
    /// <inheritdoc/>
    public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult(greeting.Greet(input));
}

/// <summary>Function-based orchestrations and activities alongside the generated class-based wrappers.</summary>
public static class GeneratedFunctions
{
    /// <summary>A function-based orchestrator that calls the class-based and function-based activities.</summary>
    /// <param name="context">The orchestration context.</param>
    /// <returns>The shouted greeting.</returns>
    [Function(nameof(ShoutingOrchestrator))]
    public static async Task<string> ShoutingOrchestrator([OrchestrationTrigger] TaskOrchestrationContext context)
    {
        string greeting = await context.CallActivityAsync<string>(nameof(GreetActivity), context.GetInput<string>());
        return await context.CallActivityAsync<string>(nameof(ShoutActivity), greeting);
    }

    /// <summary>A function-based activity.</summary>
    /// <param name="input">The text to shout.</param>
    /// <returns>The upper-cased text.</returns>
    [Function(nameof(ShoutActivity))]
    public static string ShoutActivity([ActivityTrigger] string input) => input.ToUpperInvariant() + "!";
}