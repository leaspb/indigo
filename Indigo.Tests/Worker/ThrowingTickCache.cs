using System.Collections.Concurrent;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class ThrowingTickCache : ITickCache
{
    private readonly string _tickerToThrow;
    private readonly ConcurrentBag<NormalizedTick> _storedTicks = [];

    public ThrowingTickCache(string tickerToThrow)
    {
        _tickerToThrow = tickerToThrow;
    }

    public IReadOnlyCollection<NormalizedTick> StoredTicks => _storedTicks.ToArray();

    public Task SetLatestAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        if (tick.Ticker == _tickerToThrow)
        {
            throw new InvalidOperationException("cache unavailable");
        }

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
}
