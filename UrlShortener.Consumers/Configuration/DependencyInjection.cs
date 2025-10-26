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
        services.AddDbContextFactory<AppDbContext>((serviceProvider, options) =>
        {
            var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

            options.UseNpgsql(connectionString)
                .UseLoggerFactory(loggerFactory);

            // Enable sensitive data logging in development only
            var environment = configuration.GetValue<string>("DOTNET_ENVIRONMENT");
            if (environment == "Development")
            {
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }
        });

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
            var environment = builder.Environment.EnvironmentName;
            var appName = configuration["ApplicationName"] ?? "UrlShortener.Consumers";

            var isDevelopment = environment.Equals("Development", StringComparison.OrdinalIgnoreCase);

            loggerConfiguration
                // Enrichment - add contextual information to all logs
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", appName)
                .Enrich.WithProperty("Environment", environment)
                .Enrich.WithProperty("MachineName", Environment.MachineName)
                .Enrich.WithProperty("ProcessId", Environment.ProcessId)

                // Minimum level configuration - Debug for Development, Information for others
                .MinimumLevel.Is(isDevelopment
                    ? Serilog.Events.LogEventLevel.Debug
                    : Serilog.Events.LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command",
                    Serilog.Events.LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Infrastructure",
                    Serilog.Events.LogEventLevel.Warning)
                .MinimumLevel.Override("System", Serilog.Events.LogEventLevel.Warning)
                .MinimumLevel.Override("RabbitMQ.Client", Serilog.Events.LogEventLevel.Warning)

                // Console sink with structured output
                .WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} " +
                                   "{Properties:j}{NewLine}{Exception}",
                    theme: Serilog.Sinks.SystemConsole.Themes.AnsiConsoleTheme.Code);

            // Rolling file sink for Development environment only
            if (isDevelopment)
            {
                var logsPath = configuration["Logging:FilePath"] ?? "logs/urlshortener-consumers-.log";

                loggerConfiguration.WriteTo.File(
                    path: logsPath,
                    rollingInterval: Serilog.RollingInterval.Day,
                    retainedFileCountLimit: 7, // Keep 7 days of logs
                    fileSizeLimitBytes: 100_000_000, // 100 MB per file
                    rollOnFileSizeLimit: true,
                    outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u3}] [{SourceContext}] " +
                                   "{Message:lj}{NewLine}{Properties:j}{NewLine}{Exception}",
                    shared: true // Allow multiple processes to write to the same file
                );

                Console.WriteLine($"[Serilog] Rolling file logging enabled for Development: {logsPath}");
            }

            // Elasticsearch sink with enhanced configuration
            loggerConfiguration.WriteTo.Elasticsearch(new ElasticsearchSinkOptions(
                new Uri(configuration["Elastic:Url"] ?? "http://localhost:9200"))
            {
                AutoRegisterTemplate = true,
                AutoRegisterTemplateVersion = Serilog.Sinks.Elasticsearch.AutoRegisterTemplateVersion.ESv7,
                DetectElasticsearchVersion = true,
                PipelineName = configuration["Elastic:IngestPipeline"],
                IndexFormat = $"urlshortener-consumers-logs-{environment.ToLower()}-{{0:yyyy.MM.dd}}",
                NumberOfShards = 2,
                NumberOfReplicas = 1,
                EmitEventFailure = Serilog.Sinks.Elasticsearch.EmitEventFailureHandling.WriteToSelfLog,
                FailureCallback = (logEvent, exception) => Console.WriteLine($"Unable to submit event to Elasticsearch: {logEvent.MessageTemplate}"),
                ModifyConnectionSettings = x => x.BasicAuthentication(
                    configuration["Elastic:Username"],
                    configuration["Elastic:Password"])
            });
        });
    }
}
