using Microsoft.DurableTask;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Describes a concrete SDK orchestrator discovered in an explicitly selected assembly.</summary>
internal sealed class ClassDurableTaskOrchestrator(Type type) : IDurableTaskOrchestratorDiscovery
{
    /// <inheritdoc/>
    public MemberInfo Member => type;

    /// <inheritdoc/>
    public Type? InstanceType => type;

    /// <inheritdoc/>
    public ITaskOrchestrator Bind(Func<TaskOrchestrationContext, object?> instance, Func<DataConverter> converter, DurableTaskDiscoveryRun lifetime)
        => new RegistryDurableTaskOrchestrator(provider => (ITaskOrchestrator)ActivatorUtilities.GetServiceOrCreateInstance(provider, type), lifetime).Create();
}
