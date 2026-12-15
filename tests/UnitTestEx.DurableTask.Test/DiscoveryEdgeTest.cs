using Microsoft.DurableTask;
using NUnit.Framework;
using System.Reflection;
using System.Reflection.Emit;
using UnitTestEx.Azure.Functions.Durable.TestHost;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Verifies selected-assembly discovery, SDK names and early rejection of invalid classes.</summary>
[TestFixture]
public sealed class DiscoveryEdgeTest
{
    /// <summary>Canary for the referenced SDK: orchestrators registered by type (which the SDK constructs parameterlessly) are adapted to constructor injection for both registry overloads.</summary>
    /// <param name="byGeneric">Whether to use 'AddOrchestrator&lt;T&gt;()' rather than 'AddOrchestrator(name, Type)'.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TypeRegisteredOrchestratorUsesInjection(bool byGeneric)
    {
        using var tester = GenericTester.Create<DurableEntryPoint>();
        await using var run = await tester.DurableTask()
            .ConfigureRegistry(registry => (byGeneric ? registry.AddOrchestrator<ScopedOrchestrator>() : registry.AddOrchestrator("ScopedFlow", typeof(ScopedOrchestrator))).AddActivity<ScopedActivity>())
            .Orchestrator<FlowInput, string>("ScopedFlow")
            .Activity<string, string>("MockWork", (_, _) => "canary")
            .StartAsync(new FlowInput("work", TimeSpan.FromMilliseconds(50)));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        Assert.That(result.Output, Does.EndWith("|canary|timeout"));
    }

    /// <summary>Rejects abstract or open generic task types before starting an SDK host.</summary>
    /// <param name="abstractType">Whether to create an abstract type rather than an open generic type.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void RejectsNonConcreteTypes(bool abstractType)
    {
        Type marker = CreateAssembly([(abstractType ? "AbstractActivity" : "OpenActivity", null)], abstractType, !abstractType);
        using var tester = GenericTester.Create();
        var error = Assert.Throws<TargetInvocationException>(() => Discover(tester.DurableTask(), marker));
        Assert.That(error!.InnerException, Is.TypeOf<NotSupportedException>());
        Assert.That(error.InnerException!.Message, Does.Contain(abstractType ? "AbstractActivity" : "OpenActivity").And.Contain("concrete and closed"));
    }

    /// <summary>Rejects duplicate attribute names with both task identities in the error.</summary>
    [Test]
    public void RejectsDuplicateNames()
    {
        Type marker = CreateAssembly([("First", "Duplicate"), ("Second", "Duplicate")]);
        using var tester = GenericTester.Create();
        var error = Assert.Throws<TargetInvocationException>(() => Discover(tester.DurableTask(), marker));
        Assert.That(error!.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(error.InnerException!.Message, Does.Contain("Duplicate").And.Contain("First").And.Contain("Second"));
    }

    /// <summary>Uses the class name for an unannotated class or an unnamed '[DurableTask]' attribute, and lets explicit registrations override discovered tasks.</summary>
    /// <param name="unnamedAttribute">Whether the class has an unnamed '[DurableTask]' attribute rather than none.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TypeNameAndExplicitOverride(bool unnamedAttribute)
    {
        Type marker = CreateAssembly([("PlainActivity", unnamedAttribute ? string.Empty : null)]);
        using var tester = GenericTester.Create();
        var builder = Discover(tester.DurableTask(), marker);
        await using (var real = await builder.Orchestrator<string, string>("Real", (context, input) => context.CallActivityAsync<string>("PlainActivity", input)).StartAsync("value"))
            await real.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("value"));
        await using var mocked = await builder.Orchestrator<string, string>("Mocked", (context, input) => context.CallActivityAsync<string>("PlainActivity", input))
            .Activity<string, string>("PlainActivity", (_, _) => "override")
            .StartAsync("value");
        await mocked.WaitForCompletionAsync(assert: result => result.AssertCompleted().AssertOutput("override"));
        mocked.Verify();
    }

    /// <summary>Invokes the marker-generic discovery API with a runtime-created test assembly.</summary>
    private static DurableTaskTestBuilder<T, T> Discover<T>(DurableTaskTestBuilder<T, T> builder, Type marker) where T : Abstractions.TesterBase<T>
        => (DurableTaskTestBuilder<T, T>)builder.GetType().GetMethods().Single(method => method.Name == "WithSelfDiscovery" && method.IsGenericMethod)
            .MakeGenericMethod(marker).Invoke(builder, null)!;

    /// <summary>Creates a bounded discovery assembly without contaminating the normal application's task assembly; an empty task name applies an unnamed '[DurableTask]' attribute.</summary>
    private static Type CreateAssembly((string TypeName, string? TaskName)[] types, bool abstractType = false, bool generic = false)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"Discovery_{Guid.NewGuid():N}"), AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule("Tasks");
        Type marker = module.DefineType("Marker", TypeAttributes.Public | TypeAttributes.Sealed).CreateType()!;
        foreach (var item in types)
        {
            var type = module.DefineType(item.TypeName, TypeAttributes.Public | (abstractType ? TypeAttributes.Abstract : TypeAttributes.Sealed), typeof(TaskActivity<string, string>));
            if (generic)
                type.DefineGenericParameters("T");
            if (item.TaskName is not null)
                type.SetCustomAttribute(new CustomAttributeBuilder(typeof(DurableTaskAttribute).GetConstructor([typeof(string)])!, [item.TaskName.Length == 0 ? null : item.TaskName]));
            if (!abstractType)
            {
                var method = type.DefineMethod("RunAsync", MethodAttributes.Public | MethodAttributes.Virtual, typeof(Task<string>), [typeof(TaskActivityContext), typeof(string)]);
                var il = method.GetILGenerator();
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Call, typeof(Task).GetMethods().Single(method => method.Name == "FromResult").MakeGenericMethod(typeof(string)));
                il.Emit(OpCodes.Ret);
                type.DefineMethodOverride(method, typeof(TaskActivity<string, string>).GetMethod("RunAsync")!);
            }
            _ = type.CreateType();
        }
        return marker;
    }
}
