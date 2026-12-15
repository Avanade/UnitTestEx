using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Runs a discovered class orchestration from an API tester fixture with captured logging.</summary>
[TestFixture]
public sealed class ApiDurableTaskTest : WithApiTester<Api.Program>
{
    /// <inheritdoc/>
    protected override void OnConfiguration()
    {
        Test.UseAdditionalConfiguration([new("SpecialKey", "VerySpecialValue")]);
        Test.ConfigureServices(services => services.AddScoped<ScopedProbe>());
    }

    /// <summary>Uses the API application's services without a Functions host or Durable worker.</summary>
    [Test]
    public async Task ApiFixtureRunsClassOrchestration()
    {
        await using var run = await Test.DurableTask().WithSelfDiscovery<ScopedOrchestrator>()
            .Orchestrator<FlowInput, string>("ScopedFlow")
            .Activity<string, string>("MockWork", (_, _) => "api")
            .StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(100)));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        Assert.That(result.Output, Does.EndWith("|api|timeout"));
        run.Verify();
    }
}
