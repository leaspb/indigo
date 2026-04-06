using Indigo.Domain.Models;

namespace Indigo.Application.Abstractions;

public interface ITickCache
{
    Task SetLatestAsync(NormalizedTick tick, CancellationToken cancellationToken);

    Task<IReadOnlyCollection<NormalizedTick>> GetAllLatestAsync(CancellationToken cancellationToken);
}
