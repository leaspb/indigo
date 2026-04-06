using System.Threading.Channels;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Models;
using Indigo.Infrastructure.DependencyInjection;
using Indigo.Worker;
using Indigo.Worker.HostedServices;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File("logs/worker-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7)
    .CreateLogger();

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSerilog();

builder.Services.AddIndigoSharedOptions(builder.Configuration);
builder.Services.AddIndigoWorkerOptions(builder.Configuration);
builder.Services.AddIndigoCoreInfrastructure(builder.Configuration);
builder.Services.AddIndigoExchangeIngestion(builder.Configuration);

builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PipelineOptions>>().Value;
    return Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(options.ChannelCapacity)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });
});

builder.Services.AddSingleton<NormalizationService>();
builder.Services.AddSingleton<IReadOnlyDictionary<string, DedupWindow>>(serviceProvider =>
{
    var pipelineOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PipelineOptions>>().Value;
    var exchangeOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<List<ExchangeOptions>>>().Value;

    return exchangeOptions.ToDictionary(
        exchange => exchange.Name,
        _ => new DedupWindow(pipelineOptions.DedupWindowSize),
        StringComparer.OrdinalIgnoreCase);
});
builder.Services.AddSingleton<TickPipeline>();
builder.Services.AddHostedService<WorkerBootstrapService>();
builder.Services.AddHostedService<PartitionMaintenanceService>();
builder.Services.AddHostedService<ExchangeHostedService>();
builder.Services.AddHostedService<BatchWriterService>();

var host = builder.Build();
host.Run();
