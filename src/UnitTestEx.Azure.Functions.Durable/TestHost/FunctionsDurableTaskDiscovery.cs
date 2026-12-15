using Microsoft.Azure.Functions.Worker;
using System.CodeDom.Compiler;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Adds Functions attribute-based methods to the host-neutral class discovery results.</summary>
internal static class FunctionsDurableTaskDiscovery
{
    /// <summary>Scans the selected assembly for supported Functions activities and orchestrations.</summary>
    internal static void Scan(Assembly assembly, DurableTaskDiscovery discovery)
    {
        foreach (MethodInfo method in assembly.GetTypes().SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
        {
            FunctionAttribute? function = method.GetCustomAttribute<FunctionAttribute>();
            if (function is null)
                continue;

            bool activity = method.GetParameters().Any(DiscoveredDurableTaskActivity.IsActivityInput);
            bool orchestration = method.GetParameters().Any(DiscoveredDurableTaskOrchestrator.IsOrchestrationInput);
            if (!activity && !orchestration)
                continue;

            if (activity && orchestration)
                throw new NotSupportedException($"Discovered function '{function.Name}' cannot be both an activity and an orchestration.");

            ArgumentException.ThrowIfNullOrWhiteSpace(function.Name);
            if (IsDurableTaskGeneratorWrapper(method))
            {
                EnsureForwardedClassDiscovered(discovery, method, function.Name, activity);
                continue;
            }

            if (activity)
                discovery.AddActivity(function.Name, new DiscoveredDurableTaskActivity(method));
            else
                discovery.AddOrchestrator(function.Name, new DiscoveredDurableTaskOrchestrator(method));
        }
    }

    /// <summary>Verifies that a generated forwarder's class-based task was discovered (the class scan precedes the method scan), so the forwarder can be skipped without hiding a missing task.</summary>
    private static void EnsureForwardedClassDiscovered(DurableTaskDiscovery discovery, MethodInfo method, string name, bool activity)
    {
        MemberInfo? member = activity ? discovery.Activities.GetValueOrDefault(name)?.Member : discovery.Orchestrators.GetValueOrDefault(name)?.Member;
        if (member is not Type)
            throw new InvalidOperationException($"Generated Durable Task function '{name}' ('{method.DeclaringType?.FullName}.{method.Name}') forwards to a class-based {(activity ? "activity" : "orchestrator")} that was not discovered; "
                + "ensure the [DurableTask] class is concrete and declared in the scanned assembly.");
    }

    /// <summary>Determines whether a function is a 'Microsoft.DurableTask.Generators' wrapper delegating to a class-based task; the class is the real task and is found by class discovery.</summary>
    /// <remarks>Matches only the generator's emitted declaring type (or a generated-code attribute from the Durable Task generators), so user-authored duplicate names still fail.</remarks>
    private static bool IsDurableTaskGeneratorWrapper(MethodInfo method)
    {
        static bool IsDurableTaskGenerated(MemberInfo? member) => member?.GetCustomAttribute<GeneratedCodeAttribute>()?.Tool?.StartsWith("Microsoft.DurableTask", StringComparison.Ordinal) == true;
        return method.DeclaringType?.FullName == "Microsoft.DurableTask.GeneratedDurableTaskExtensions" || IsDurableTaskGenerated(method) || IsDurableTaskGenerated(method.DeclaringType);
    }
}
