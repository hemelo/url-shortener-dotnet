var builder = WebApplication.CreateBuilder(args);

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();

// --- EF Core ---
builder.Services.AddDbContext<AppDb>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// --- Redis ---
var mux = await ConnectionMultiplexer.ConnectAsync(redisConn);
builder.Services.AddSingleton<IConnectionMultiplexer>(mux);

// --- OpenTelemetry + Jaeger ---
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t
        .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("url-shortener"))
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddEntityFrameworkCoreInstrumentation()
        .AddOtlpExporter());

// --- Serilog → Elasticsearch ---
builder.Host.UseSerilog((ctx, cfg) => cfg
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.Elasticsearch(new ElasticsearchSinkOptions(
        new Uri(ctx.Configuration["Elastic:Url"] ?? "http://localhost:9200"))
    {
        AutoRegisterTemplate = true,
        DetectElasticsearchVersion = true,
        // Route logs through an ingest pipeline that runs geoip on client.ip
        PipelineName = ctx.Configuration["Elastic:IngestPipeline"] // e.g. "geoip-pipeline"
    }));

// --- Keycloak Auth (POST only) ---
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.Authority = builder.Configuration["Keycloak:Authority"]; // e.g. http://keycloak:8080/realms/shortener
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters.ValidateAudience = false;
    });

app.Run();
