using System.Collections.Concurrent;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class RecordingTickCache : ITickCache
{
    private readonly ConcurrentBag<NormalizedTick> _storedTicks = [];

    public IReadOnlyCollection<NormalizedTick> StoredTicks => _storedTicks.ToArray();

    public Task SetLatestAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        _storedTicks.Add(tick);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyCollection<NormalizedTick>> GetAllLatestAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyCollection<NormalizedTick>>(_storedTicks.ToArray());

    public Task WaitForTickerAsync(string ticker, TimeSpan timeout)
        => TestHelpers.PollUntilAsync(
            () => _storedTicks.Any(tick => tick.Ticker == ticker),
            timeout);

    public Task WaitForCountAsync(int count, TimeSpan timeout)
        => TestHelpers.PollUntilAsync(
            () => _storedTicks.Count >= count,
            timeout);
}
