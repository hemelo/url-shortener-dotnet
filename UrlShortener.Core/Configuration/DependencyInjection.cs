using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        services.AddDbContextFactory<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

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
        // OpenTelemetry + Jaeger
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("url-shortener"))
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddEntityFrameworkCoreInstrumentation()
                .AddOtlpExporter());
    }

    public static void ConfigureSerilog(this IHostBuilder hostBuilder)
    {
        hostBuilder.UseSerilog((context, configuration) => configuration
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.Elasticsearch(new ElasticsearchSinkOptions(
                new Uri(context.Configuration["Elastic:Url"] ?? "http://localhost:9200"))
            {
                AutoRegisterTemplate = true,
                DetectElasticsearchVersion = true,
                PipelineName = context.Configuration["Elastic:IngestPipeline"]
            }));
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
