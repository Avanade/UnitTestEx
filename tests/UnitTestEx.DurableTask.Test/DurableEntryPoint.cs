using Microsoft.Extensions.DependencyInjection;

namespace UnitTestEx.DurableTask.Test;

/// <summary>Configures the ordinary generic application host used by the Durable tests.</summary>
public sealed class DurableEntryPoint
{
    /// <summary>Registers application-scoped services without configuring a Durable test host.</summary>
    /// <param name="services">The application's service collection.</param>
    public void ConfigureServices(IServiceCollection services) => services.AddScoped<ScopedProbe>();
}
