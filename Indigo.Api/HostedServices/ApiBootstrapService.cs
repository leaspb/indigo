using Indigo.Application.Abstractions;

namespace Indigo.Api.HostedServices;

/// <summary>
/// Ensures the database schema exists at API startup.
/// Primary schema ownership resides with the Worker (WorkerBootstrapService);
/// this is a lightweight safety net for API-only deployments.
/// </summary>
public sealed class ApiBootstrapService : IHostedService
{
    private readonly ISchemaManager _schemaManager;

    public ApiBootstrapService(ISchemaManager schemaManager)
    {
        _schemaManager = schemaManager;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Apply only if the Worker has not already done so — DDL is idempotent.
        await _schemaManager.ApplyMigrationAsync(cancellationToken);
        await _schemaManager.EnsurePartitionsExistAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
