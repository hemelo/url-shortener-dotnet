using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RabbitMQ.Client;
using Serilog;
using Serilog.Sinks.Elasticsearch;
using StackExchange.Redis;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Application.Services;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Infrastructure.Messaging;
using UrlShortener.Core.Infrastructure.Resilience.HealthChecks;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Core.Configuration;

public static class DependencyInjection
{
    public static void AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Application Services
        services.AddScoped<IUrlShortenerService, UrlShortenerService>();
        services.AddScoped<IUrlRedirectService, UrlRedirectService>();

        // Note: Event consumers are now handled by the dedicated UrlShortener.Consumers project
    }

    public static void AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Database
        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

            options.UseNpgsql(configuration.GetConnectionString("Default"))
                .UseLoggerFactory(loggerFactory);

            // Enable sensitive data logging in development only
            var environment = configuration.GetValue<string>("ASPNETCORE_ENVIRONMENT");
            if (environment == "Development")
            {
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }
        });

        services.AddDbContextFactory<AppDbContext>((serviceProvider, options) =>
        {
            var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

            options.UseNpgsql(configuration.GetConnectionString("Default"))
                .UseLoggerFactory(loggerFactory);

            // Enable sensitive data logging in development only
            var environment = configuration.GetValue<string>("ASPNETCORE_ENVIRONMENT");
            if (environment == "Development")
            {
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }
        });

        // Redis
        var redisConnection = configuration["Redis"] ?? "localhost:6379";
        var multiplexer = ConnectionMultiplexer.Connect(redisConnection);
        services.AddSingleton<IConnectionMultiplexer>(multiplexer);

        // Cache Services
        services.AddSingleton<ICacheService, RedisCacheService>();

        // RabbitMQ
        var rabbitMqHost = configuration["RabbitMQ:Host"] ?? "localhost";
        var rabbitMqPort = configuration.GetValue<int>("RabbitMQ:Port", 5672);
        var rabbitMqUser = configuration["RabbitMQ:Username"] ?? "guest";
        var rabbitMqPass = configuration["RabbitMQ:Password"] ?? "guest";

        var factory = new ConnectionFactory
        {
            HostName = rabbitMqHost,
            Port = rabbitMqPort,
            UserName = rabbitMqUser,
            Password = rabbitMqPass,
            AutomaticRecoveryEnabled = true, // Auto-reconnect on connection failures
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10),
            RequestedHeartbeat = TimeSpan.FromSeconds(60), // Detect dead connections
            ContinuationTimeout = TimeSpan.FromSeconds(20) // Timeout for async operations
        };

        var connection = factory.CreateConnectionAsync("url-shortener-core-publisher").GetAwaiter().GetResult();
        services.AddSingleton(connection);

        // Messaging Services - RabbitMqEventPublisher now has built-in resilience
        services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
    }

    public static void AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        var serviceName = configuration["ApplicationName"] ?? "url-shortener";
        var serviceVersion = configuration["ServiceVersion"] ?? "1.0.0";
        var environment = configuration.GetValue<string>("ASPNETCORE_ENVIRONMENT") ?? "Development";

        // Add metrics collector
        services.AddSingleton<Infrastructure.Observability.MetricsCollector>();

        // OpenTelemetry with tracing and metrics
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName: serviceName, serviceVersion: serviceVersion)
                .AddAttributes(new Dictionary<string, object>
                {
                    ["environment"] = environment,
                    ["host.name"] = Environment.MachineName
                }))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.RecordException = true;
                    options.EnrichWithHttpRequest = (activity, request) =>
                    {
                        activity.SetTag("http.request_content_type", request.ContentType);
                        activity.SetTag("http.request_content_length", request.ContentLength);
                    };
                    options.EnrichWithHttpResponse = (activity, response) =>
                    {
                        activity.SetTag("http.response_content_type", response.ContentType);
                        activity.SetTag("http.response_content_length", response.ContentLength);
                    };
                })
                .AddHttpClientInstrumentation()
                .AddEntityFrameworkCoreInstrumentation(options =>
                {
                    options.EnrichWithIDbCommand = (activity, command) =>
                    {
                        activity.SetTag("db.statement", command.CommandText);
                        activity.SetTag("db.statement_length", command.CommandText?.Length ?? 0);
                    };
                })
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = new Uri(configuration["OpenTelemetry:OtlpEndpoint"] ?? "http://localhost:4317");
                }))
            .WithMetrics(builder =>
            {
                builder.AddPrometheusExporter();

                builder.AddMeter("Microsoft.AspNetCore.Hosting",
                                "Microsoft.AspNetCore.Server.Kestrel");
                builder.AddView("http.server.request.duration",
                    new ExplicitBucketHistogramConfiguration
                    {
                        Boundaries = new double[] { 0, 0.005, 0.01, 0.025, 0.05,
                            0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10 }
                    });
            });

        // Add Prometheus endpoint
        services.AddMetrics();
    }

    public static void ConfigureSerilog(this IHostBuilder hostBuilder)
    {
        hostBuilder.UseSerilog((context, configuration) =>
        {
            var environment = context.HostingEnvironment.EnvironmentName;
            var appName = context.Configuration["ApplicationName"] ?? "UrlShortener.API";

            var isDevelopment = environment.Equals("Development", StringComparison.OrdinalIgnoreCase);

            configuration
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

                // Console sink with structured output
                .WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} " +
                                   "{Properties:j}{NewLine}{Exception}",
                    theme: Serilog.Sinks.SystemConsole.Themes.AnsiConsoleTheme.Code);

            // Rolling file sink for Development environment only
            if (isDevelopment)
            {
                var logsPath = context.Configuration["Logging:FilePath"] ?? "logs/urlshortener-api-.log";

                configuration.WriteTo.File(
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
            configuration.WriteTo.Elasticsearch(new ElasticsearchSinkOptions(
                new Uri(context.Configuration["Elastic:Url"] ?? "http://localhost:9200"))
            {
                AutoRegisterTemplate = true,
                AutoRegisterTemplateVersion = Serilog.Sinks.Elasticsearch.AutoRegisterTemplateVersion.ESv7,
                DetectElasticsearchVersion = true,
                PipelineName = context.Configuration["Elastic:IngestPipeline"],
                IndexFormat = $"urlshortener-api-logs-{environment.ToLower()}-{{0:yyyy.MM.dd}}",
                NumberOfShards = 2,
                NumberOfReplicas = 1,
                EmitEventFailure = Serilog.Sinks.Elasticsearch.EmitEventFailureHandling.WriteToSelfLog,
                FailureCallback = (logEvent, exception) => Console.WriteLine($"Unable to submit event to Elasticsearch: {logEvent.MessageTemplate}"),
                ModifyConnectionSettings = x => x.BasicAuthentication(
                    context.Configuration["Elastic:Username"],
                    context.Configuration["Elastic:Password"])
            });
        });
    }

    public static void AddAuthenticationServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = configuration["Keycloak:Authority"];
                options.RequireHttpsMetadata = false;
                options.TokenValidationParameters.ValidateAudience = false;
            });

        services.AddAuthorization();
    }

    public static void AddBackgroundServices(this IServiceCollection services)
    {
        // Note: RabbitMQ consumers are now handled by the dedicated UrlShortener.Consumers project
        // No background services needed in the Core API project
    }

    public static void AddHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        var healthChecksBuilder = services.AddHealthChecks();

        // PostgreSQL health check with retry
        healthChecksBuilder.AddNpgSql(
            configuration.GetConnectionString("Default")!,
            name: "postgresql",
            failureStatus: HealthStatus.Unhealthy,
            tags: new[] { "ready", "db" });

        // Redis health check
        healthChecksBuilder.AddCheck<RedisHealthCheck>(
            name: "redis",
            failureStatus: HealthStatus.Degraded,
            tags: new[] { "ready", "cache" });

        // RabbitMQ health check
        healthChecksBuilder.AddCheck<RabbitMqHealthCheck>(
            name: "rabbitmq",
            failureStatus: HealthStatus.Degraded,
            tags: new[] { "ready", "messaging" });

        // Register custom health checks
        services.AddSingleton<RabbitMqHealthCheck>();
        services.AddSingleton<RedisHealthCheck>();
    }
}
