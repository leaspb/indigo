using Indigo.Application.Abstractions;

namespace Indigo.Worker.HostedServices;

public sealed class PartitionMaintenanceService : BackgroundService
{
    private readonly ISchemaManager _schemaManager;
    private readonly ILogger<PartitionMaintenanceService> _logger;

    public PartitionMaintenanceService(
        ISchemaManager schemaManager,
        ILogger<PartitionMaintenanceService> logger)
    {
        _schemaManager = schemaManager;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            var nextMidnight = now.Date.AddDays(1);
            var delay = nextMidnight - now;

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await _schemaManager.EnsurePartitionsExistAsync(stoppingToken);
                await _schemaManager.DropOldPartitionsAsync(stoppingToken);
                _logger.LogInformation("Partition maintenance completed.");
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(exception, "Partition maintenance failed. Will retry next cycle.");
            }
        }
    }
}
