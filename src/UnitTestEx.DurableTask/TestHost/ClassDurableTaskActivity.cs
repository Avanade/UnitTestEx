using Microsoft.DurableTask;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Describes a concrete SDK activity discovered in an explicitly selected assembly.</summary>
internal sealed class ClassDurableTaskActivity(Type type) : IDurableTaskActivityDiscovery
{
    /// <inheritdoc/>
    public MemberInfo Member => type;

    /// <inheritdoc/>
    public ITaskActivity Bind(IServiceProvider services, DurableTaskDiscoveryRun lifetime)
        => new RegistryDurableTaskActivity(provider => (ITaskActivity)ActivatorUtilities.GetServiceOrCreateInstance(provider, type), lifetime);
}
