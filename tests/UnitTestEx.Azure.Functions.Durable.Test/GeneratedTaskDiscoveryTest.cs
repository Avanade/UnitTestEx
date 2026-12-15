using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Collections.Concurrent;
using UnitTestEx.Azure.Functions.Durable.TestHost;
using UnitTestEx.DurableFunction.Generated;

namespace UnitTestEx.Azure.Functions.Durable.Test;

/// <summary>Verifies self-discovery of an application using the 'Microsoft.DurableTask.Generators' source generator, whose emitted Functions wrappers defer to the class-based tasks.</summary>
[TestFixture]
public sealed class GeneratedTaskDiscoveryTest
{
    /// <summary>Runs class-based and function-based orchestrations, each calling the class-based activity (resolved with a scoped application dependency) and the function-based activity.</summary>
    /// <param name="orchestration">The orchestration name to start.</param>
    [TestCase(nameof(GreetingOrchestrator))]
    [TestCase(nameof(GeneratedFunctions.ShoutingOrchestrator))]
    public async Task GeneratorWrappersDeferToClassDiscovery(string orchestration)
    {
        var greetings = new ConcurrentBag<GreetingService>();
        using var functions = FunctionTester.Create<GreetingOrchestrator>();
        functions.ConfigureServices(services => services.AddScoped(_ =>
        {
            var greeting = new GreetingService();
            greetings.Add(greeting);
            return greeting;
        }));

        await using var run = await functions.DurableTask().WithSelfDiscovery().Orchestrator<string, string>(orchestration).StartAsync("world");
        await run.WaitForCompletionAsync(TimeSpan.FromSeconds(10), result => result.AssertCompleted().AssertOutput("HELLO WORLD!"));
        Assert.That(greetings, Has.Count.EqualTo(1), "The class-based activity's dependency must be resolved from the application's scoped services.");
    }
}
