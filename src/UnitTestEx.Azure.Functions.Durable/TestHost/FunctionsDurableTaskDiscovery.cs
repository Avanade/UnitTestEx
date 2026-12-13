using Microsoft.Azure.Functions.Worker;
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
            if (activity)
                discovery.AddActivity(function.Name, new DiscoveredDurableTaskActivity(method));
            else
                discovery.AddOrchestrator(function.Name, new DiscoveredDurableTaskOrchestrator(method));
        }
    }
}
