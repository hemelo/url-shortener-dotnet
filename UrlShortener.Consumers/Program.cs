using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Serilog;
using UrlShortener.Consumers.Configuration;
using UrlShortener.Consumers.Consumers;
using UrlShortener.Consumers.Infrastructure.Data;
using UrlShortener.Consumers.Services;
using UrlShortener.Messaging.Contracts.Events;
using UrlShortener.Messaging.Contracts.Interfaces;

// Configure Serilog
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting UrlShortener.Consumers");

    var builder = Host.CreateApplicationBuilder(args);

    // Configure Serilog from appsettings.json
    builder.Services.AddSerilog((services, lc) => lc
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    // Configure RabbitMQ options
    builder.Services.Configure<RabbitMqOptions>(
        builder.Configuration.GetSection(RabbitMqOptions.SectionName));

    // Database
    var connectionString = builder.Configuration.GetConnectionString("Default");
    builder.Services.AddDbContextFactory<AppDbContext>(options =>
        options.UseNpgsql(connectionString));

    // RabbitMQ Connection
    var rabbitMqConfig = builder.Configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>()
                         ?? new RabbitMqOptions();

    var factory = new ConnectionFactory
    {
        HostName = rabbitMqConfig.Host,
        Port = rabbitMqConfig.Port,
        UserName = rabbitMqConfig.Username,
        Password = rabbitMqConfig.Password,
        DispatchConsumersAsync = true,
        AutomaticRecoveryEnabled = true,
        NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
    };

    var connection = factory.CreateConnection();
    builder.Services.AddSingleton(connection);

    // Event Consumers - Register all event handlers
    builder.Services.AddScoped<IEventConsumer<UrlClickedEvent>, UrlClickEventConsumer>();

    // Register the consumer factory
    builder.Services.AddSingleton<ConsumerHostFactory>();

    // Register multiple consumer background services based on configuration
    var enabledQueues = rabbitMqConfig.Queues.Where(q => q.Enabled).ToList();

    Log.Information("Registering {Count} consumer queue(s)", enabledQueues.Count);

    foreach (var queueConfig in enabledQueues)
    {
        Log.Information(
            "Registering consumer: Queue={QueueName}, EventType={EventType}, RoutingKey={RoutingKey}",
            queueConfig.QueueName,
            queueConfig.EventType,
            queueConfig.RoutingKey);

        // Capture the queue config in a local variable to avoid closure issues
        var capturedConfig = queueConfig;

        // Register each queue's consumer as its own hosted service using the factory
        builder.Services.AddHostedService(sp =>
        {
            var factory = sp.GetRequiredService<ConsumerHostFactory>();
            return factory.CreateConsumer(capturedConfig);
        });
    }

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
