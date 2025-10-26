using Microsoft.Extensions.Hosting;
using Serilog;
using UrlShortener.Consumers.Configuration;

// Configure Serilog
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting UrlShortener.Consumers");

    var builder = Host.CreateApplicationBuilder(args);

    // Configure services using dependency injection extensions
    builder.ConfigureSerilog();
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddApplicationServices();
    builder.Services.AddConsumerHostedServices(builder.Configuration);

    var host = builder.Build();

    Log.Information("All consumer services registered. Starting host...");

    await host.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

return 0;
