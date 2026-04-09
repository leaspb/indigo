using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class SequencedRepository : ITickRepository
{
    private readonly Queue<Func<IReadOnlyCollection<NormalizedTick>, Exception?>> _behaviors;

    public SequencedRepository(params Func<IReadOnlyCollection<NormalizedTick>, Exception?>[] behaviors)
    {
        _behaviors = new Queue<Func<IReadOnlyCollection<NormalizedTick>, Exception?>>(behaviors);
    }

    public int AttemptCount { get; private set; }

    public Task SeedSourcesAsync(IEnumerable<string> sourceNames, CancellationToken cancellationToken) => Task.CompletedTask;

    public IReadOnlyDictionary<string, int> GetSourceIdMap() => new Dictionary<string, int>();

    public Task BulkInsertAsync(IReadOnlyCollection<NormalizedTick> ticks, CancellationToken cancellationToken)
    {
        AttemptCount++;

        if (_behaviors.Count > 0)
        {
            var exception = _behaviors.Dequeue().Invoke(ticks);
            if (exception is not null)
            {
                throw exception;
            }
        }

        return Task.CompletedTask;
    }
}
