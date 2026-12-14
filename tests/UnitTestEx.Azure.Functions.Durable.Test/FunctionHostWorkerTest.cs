using Microsoft.DurableTask.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using UnitTestEx.Azure.Functions.Durable.TestHost;
using UnitTestEx.DurableFunction;

namespace UnitTestEx.Azure.Functions.Durable.Test;

/// <summary>Verifies the application Durable Task worker guard applies consistently to FunctionTester.</summary>
[TestFixture]
public sealed class FunctionHostWorkerTest
{
    /// <summary>The Functions Durable extension registers no application worker, so existing usage needs no 'UseDurableTask()'.</summary>
    [Test]
    public void FunctionsExtensionNeedsNoUse()
    {
        using var functions = FunctionTester.Create<WorkflowActivities>();
        Assert.That(functions.DurableTask(), Is.Not.Null);
        Assert.That(functions.Services.GetServices<IConfigureOptions<DurableTaskWorkerOptions>>(), Is.Empty);
    }

    /// <summary>An application-registered worker requires 'UseDurableTask()', which removes it.</summary>
    [Test]
    public void ApplicationWorkerRequiresUse()
    {
        using (var functions = FunctionTester.Create<WorkflowActivities>().ConfigureServices(services => services.AddDurableTaskWorker()))
        {
            var ex = Assert.Throws<InvalidOperationException>(() => functions.DurableTask());
            Assert.That(ex!.Message, Does.Contain("UseDurableTask()"));
            Assert.ThrowsAsync<InvalidOperationException>(() => functions.StartDurableTaskTestHostAsync(_ => { }));
        }

        using var managed = FunctionTester.Create<WorkflowActivities>().ConfigureServices(services => services.AddDurableTaskWorker()).UseDurableTask();
        Assert.That(managed.DurableTask(), Is.Not.Null);
    }
}
