using Microsoft.OpenApi.Models;
using Serilog;
using UrlShortener.Core.Configuration;
using UrlShortener.Core.Presentation.Endpoints;
using UrlShortener.Core.Shared.Extensions;
using UrlShortener.Core.Shared.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Configure Serilog
builder.Host.ConfigureSerilog();

// Add API Services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Version = "v1",
        Title = "UrlShortener API",
        Description = "REST API for creating, redirecting, and analysing shortened URLs.",
        Contact = new OpenApiContact
        {
            Name = "UrlShortener Team",
            Email = "support@urlshortener.local"
        }
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme. Example: \"Authorization: Bearer {token}\"",
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Add Application Layer
builder.Services.AddApplicationServices(builder.Configuration);

// Add Infrastructure Layer
builder.Services.AddInfrastructure(builder.Configuration);

// Add Observability
builder.Services.AddObservability(builder.Configuration);

// Add Authentication & Authorization
builder.Services.AddAuthenticationServices(builder.Configuration);

// Add Background Services
builder.Services.AddBackgroundServices();

// Add Health Checks
builder.Services.AddHealthChecks(builder.Configuration);

var app = builder.Build();

// Configure HTTP request pipeline
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.RoutePrefix = "docs";
    options.DocumentTitle = "UrlShortener API Docs";
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "UrlShortener API v1");
});

app.UseHttpsRedirection();
app.UseCorrelationId(); // Must be before Serilog request logging to capture correlation ID
app.UseMetrics(); // Collect metrics for all requests
app.UseSerilogRequestLogging(options =>
{
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("CorrelationId", httpContext.GetCorrelationId());
        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
        diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
        diagnosticContext.Set("UserAgent", httpContext.Request.Headers.UserAgent.ToString());
    };
});
app.UseAuthentication();
app.UseAuthorization();

// Map Endpoints
app.MapUrlEndpoints();
app.MapHealthCheckEndpoints();

// Prometheus metrics endpoint
app.MapPrometheusScrapingEndpoint("/metrics");

app.Run();
