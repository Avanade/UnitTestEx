using Microsoft.DurableTask;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Describes a validated activity and binds it to application services.</summary>
internal interface IDurableTaskActivityDiscovery
{
    /// <summary>Gets the source member used for duplicate validation.</summary>
    MemberInfo Member { get; }

    /// <summary>Creates the scoped invocation adapter.</summary>
    ITaskActivity Bind(IServiceProvider services, DurableTaskDiscoveryRun lifetime);
}
