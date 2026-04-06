using Indigo.Domain.Models;

namespace Indigo.Application.Abstractions;

public interface ITickRepository
{
    Task SeedSourcesAsync(IEnumerable<string> sourceNames, CancellationToken cancellationToken);

    IReadOnlyDictionary<string, int> GetSourceIdMap();

    Task BulkInsertAsync(IReadOnlyCollection<NormalizedTick> ticks, CancellationToken cancellationToken);
}
