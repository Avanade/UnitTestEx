using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UnitTestEx.DurableFunction.Generated;

var builder = FunctionsApplication.CreateBuilder(args);
builder.Services.AddScoped<GreetingService>();
builder.Build().Run();