using Indigo.Application.Abstractions;

namespace Indigo.Api.HostedServices;

public sealed class ApiBootstrapService : IHostedService
{
    private readonly ISchemaManager _schemaManager;

    public ApiBootstrapService(ISchemaManager schemaManager)
    {
        _schemaManager = schemaManager;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _schemaManager.ApplyMigrationAsync(cancellationToken);
        await _schemaManager.EnsurePartitionsExistAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
