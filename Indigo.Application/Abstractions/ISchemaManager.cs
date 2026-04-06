namespace Indigo.Application.Abstractions;

public interface ISchemaManager
{
    Task ApplyMigrationAsync(CancellationToken cancellationToken);

    Task EnsurePartitionsExistAsync(CancellationToken cancellationToken);

    Task DropOldPartitionsAsync(CancellationToken cancellationToken);
}
