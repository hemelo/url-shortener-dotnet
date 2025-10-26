using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Serilog;
using Serilog.Sinks.Elasticsearch;
using UrlShortener.Consumers.Consumers;
using UrlShortener.Consumers.Infrastructure.Data;
using UrlShortener.Consumers.Services;
using UrlShortener.Messaging.Contracts.Events;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Consumers.Configuration;

public static class DependencyInjection
{
    public static void AddApplicationServices(this IServiceCollection services)
    {
        // Event Consumers - Register all event handlers
        services.AddScoped<IEventConsumer<UrlClickedEvent>, UrlClickEventConsumer>();

        // Register the consumer factory
        services.AddSingleton<ConsumerHostFactory>();
    }

    public static void AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Configure RabbitMQ options
        services.Configure<RabbitMqOptions>(
            configuration.GetSection(RabbitMqOptions.SectionName));

        // Database
        var connectionString = configuration.GetConnectionString("Default");
        services.AddDbContextFactory<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        // RabbitMQ Connection
        var rabbitMqConfig = configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>()
                             ?? new RabbitMqOptions();

        var factory = new ConnectionFactory
        {
            HostName = rabbitMqConfig.Host,
            Port = rabbitMqConfig.Port,
            UserName = rabbitMqConfig.Username,
            Password = rabbitMqConfig.Password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
        };

        var connection = factory.CreateConnectionAsync().GetAwaiter().GetResult();
        services.AddSingleton(connection);
    }

    public static void AddConsumerHostedServices(this IServiceCollection services, IConfiguration configuration)
    {
        var rabbitMqConfig = configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>()
                             ?? new RabbitMqOptions();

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
            services.AddHostedService(sp =>
            {
                var factory = sp.GetRequiredService<ConsumerHostFactory>();
                return factory.CreateConsumer(capturedConfig);
            });
        }
    }

    public static void ConfigureSerilog(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSerilog((serviceProvider, loggerConfiguration) =>
        {
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();

            loggerConfiguration
                .Enrich.FromLogContext()
                .WriteTo.Console()
                .WriteTo.Elasticsearch(new ElasticsearchSinkOptions(
                    new Uri(configuration["Elastic:Url"] ?? "http://localhost:9200"))
                {
                    AutoRegisterTemplate = true,
                    DetectElasticsearchVersion = true,
                    IndexFormat = "urlshortener-consumers-{0:yyyy.MM.dd}",
                    PipelineName = configuration["Elastic:IngestPipeline"]
                });
        });
    }
}
