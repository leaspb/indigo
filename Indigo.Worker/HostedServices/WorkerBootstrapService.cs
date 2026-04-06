using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Microsoft.Extensions.Options;

namespace Indigo.Worker.HostedServices;

public sealed class WorkerBootstrapService : IHostedService
{
    private readonly ISchemaManager _schemaManager;
    private readonly ITickRepository _tickRepository;
    private readonly IReadOnlyCollection<ExchangeOptions> _exchangeOptions;

    public WorkerBootstrapService(
        ISchemaManager schemaManager,
        ITickRepository tickRepository,
        IOptions<List<ExchangeOptions>> exchangeOptions)
    {
        _schemaManager = schemaManager;
        _tickRepository = tickRepository;
        _exchangeOptions = exchangeOptions.Value;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _schemaManager.ApplyMigrationAsync(cancellationToken);
        await _schemaManager.EnsurePartitionsExistAsync(cancellationToken);
        await _tickRepository.SeedSourcesAsync(_exchangeOptions.Select(exchange => exchange.Name), cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
