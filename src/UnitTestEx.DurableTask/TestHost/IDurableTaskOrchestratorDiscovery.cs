using Microsoft.DurableTask;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Describes a validated orchestrator with a replay-owned instance.</summary>
internal interface IDurableTaskOrchestratorDiscovery
{
    /// <summary>Gets the source member used for duplicate validation.</summary>
    MemberInfo Member { get; }

    /// <summary>Gets the instance type, or null for static methods.</summary>
    Type? InstanceType { get; }

    /// <summary>Creates the SDK orchestration adapter.</summary>
    ITaskOrchestrator Bind(Func<TaskOrchestrationContext, object?> instance, Func<DataConverter> converter, DurableTaskDiscoveryRun lifetime);
}
