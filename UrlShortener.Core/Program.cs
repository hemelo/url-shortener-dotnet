using UrlShortener.Core.Configuration;
using UrlShortener.Core.Presentation.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// Configure Serilog
builder.Host.ConfigureSerilog();

// Add API Services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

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
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();

// Map Endpoints
app.MapUrlEndpoints();
app.MapHealthCheckEndpoints();

app.Run();
