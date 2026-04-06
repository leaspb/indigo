using Indigo.Api.HostedServices;
using Indigo.Api.Hubs;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Infrastructure.DependencyInjection;
using Indigo.Infrastructure.Messaging;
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

builder.Services.AddIndigoSharedOptions(builder.Configuration);
builder.Services.AddIndigoApiOptions(builder.Configuration);
builder.Services.AddIndigoCoreInfrastructure(builder.Configuration);
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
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
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/api/quotes/latest", async (ITickCache tickCache, CancellationToken cancellationToken) =>
{
    var latest = await tickCache.GetAllLatestAsync(cancellationToken);
    return Results.Ok(latest.OrderBy(tick => tick.Ticker).ThenBy(tick => tick.Source));
});
app.MapHub<TickHub>("/hub");

app.Run();

// Expose Program as a public partial class so WebApplicationFactory<Program> can boot the API in tests.
public partial class Program { }
