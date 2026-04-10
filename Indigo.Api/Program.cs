using Indigo.Api.HostedServices;
using Indigo.Api.Hubs;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Infrastructure.DependencyInjection;
using Microsoft.OpenApi.Models;
using Serilog;
using Serilog.Events;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .WriteTo.Console()
    .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7)
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();

builder.Services.AddSharedOptions(builder.Configuration);
builder.Services.AddApiOptions(builder.Configuration);
builder.Services.AddExchangeOptions(builder.Configuration);
builder.Services.AddCoreInfrastructure(builder.Configuration);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Indigo API",
        Version = "v1"
    });
});
builder.Services.AddSignalR();
builder.Services.AddCors(options =>
{
    options.AddPolicy("ApiCors", policy =>
    {
        var origins = builder.Configuration.GetSection(ApiOptions.SectionName)
            .Get<ApiOptions>()?
            .CorsOrigins;

        if (origins is { Length: > 0 })
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
        else
        {
            policy.AllowAnyOrigin()
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});
builder.Services.AddHostedService<ApiBootstrapService>();
builder.Services.AddHostedService<RedisSubscriberService>();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();
app.UseCors("ApiCors");
app.MapGet("/api/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/api/quotes/latest", async (
    ITickCache tickCache,
    Microsoft.Extensions.Options.IOptions<List<ExchangeOptions>> exchangeOptions,
    CancellationToken cancellationToken) =>
{
    var allowedPairs = exchangeOptions.Value
        .SelectMany(exchange => exchange.SymbolMappings.Values
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(ticker => (exchange.Name, Ticker: ticker)))
        .ToHashSet();

    var latest = await tickCache.GetAllLatestAsync(cancellationToken);
    var filtered = latest
        .Where(tick => allowedPairs.Contains((tick.Source, tick.Ticker)))
        .OrderBy(tick => tick.Ticker)
        .ThenBy(tick => tick.Source);

    return Results.Ok(filtered);
});
app.MapHub<TickHub>("/hub");

app.Run();

// Expose Program as a public partial class so WebApplicationFactory<Program> can boot the API in tests.
public partial class Program { }
