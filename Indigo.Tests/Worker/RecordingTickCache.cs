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

    public async Task WaitForTickerAsync(string ticker, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (_storedTicks.Any(tick => tick.Ticker == ticker))
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Ticker '{ticker}' was not observed in cache.");
    }

    public async Task WaitForCountAsync(int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (_storedTicks.Count >= count)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Cache did not reach count {count}.");
    }
}
