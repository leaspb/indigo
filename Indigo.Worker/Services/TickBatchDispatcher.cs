using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Worker.Services;

internal sealed class TickBatchDispatcher
{
    private readonly ITickCache _tickCache;
    private readonly ITickPublisher _tickPublisher;
    private readonly ILogger _logger;

    public TickBatchDispatcher(
        ITickCache tickCache,
        ITickPublisher tickPublisher,
        ILogger logger)
    {
        _tickCache = tickCache;
        _tickPublisher = tickPublisher;
        _logger = logger;
    }

    public async Task DispatchAsync(IReadOnlyCollection<NormalizedTick> batch, CancellationToken cancellationToken)
    {
        foreach (var tick in batch)
        {
            try
            {
                await _tickCache.SetLatestAsync(tick, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to cache latest tick for {Source}:{Ticker}.", tick.Source, tick.Ticker);
            }

            try
            {
                await _tickPublisher.PublishTickAsync(tick, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish tick for {Source}:{Ticker}.", tick.Source, tick.Ticker);
            }
        }
    }
}
