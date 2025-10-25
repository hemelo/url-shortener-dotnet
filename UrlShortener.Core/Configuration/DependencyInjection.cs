using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RabbitMQ.Client;
using Serilog;
using Serilog.Sinks.Elasticsearch;
using StackExchange.Redis;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Application.Services;
using UrlShortener.Core.BackgroundServices;
using UrlShortener.Core.Domain.Events;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Infrastructure.Messaging;

namespace UrlShortener.Core.Configuration;

public static class DependencyInjection
{
    public static void AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Application Services
        services.AddScoped<IUrlShortenerService, UrlShortenerService>();
        services.AddScoped<IUrlRedirectService, UrlRedirectService>();

        // Event Consumers
        services.AddScoped<IEventConsumer<UrlClickedEvent>, UrlClickEventConsumer>();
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
        services.AddSingleton<IClickCounterService, RedisClickCounterService>();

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
            DispatchConsumersAsync = true, // Enable async consumers
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
        };

        var connection = factory.CreateConnection();
        services.AddSingleton(connection);

        // Messaging Services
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
        // Add RabbitMQ consumer for processing click events
        services.AddHostedService<RabbitMqConsumerService>();

        // Optional: Keep the old Redis-based flusher as fallback
        // services.AddHostedService<ClicksFlushService>();
    }
}
