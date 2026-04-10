using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Indigo.Worker.Services;
using Microsoft.Extensions.Options;

namespace Indigo.Worker.HostedServices;

public sealed class BatchWriterService : BackgroundService
{
    private static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromSeconds(5);

    private readonly Channel<NormalizedTick> _channel;
    private readonly PipelineOptions _options;
    private readonly ILogger<BatchWriterService> _logger;
    private readonly TickBatchPersister _persister;
    private readonly TickBatchDispatcher _dispatcher;

    public BatchWriterService(
        Channel<NormalizedTick> channel,
        ITickRepository repository,
        ITickCache tickCache,
        ITickPublisher tickPublisher,
        IOptions<PipelineOptions> options,
        ILogger<BatchWriterService> logger)
    {
        _channel = channel;
        _options = options.Value;
        _logger = logger;
        _persister = new TickBatchPersister(repository, _options, logger);
        _dispatcher = new TickBatchDispatcher(tickCache, tickPublisher, logger);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<NormalizedTick>(_options.BatchSize);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (batch.Count < _options.BatchSize && _channel.Reader.TryRead(out var tick))
                {
                    batch.Add(tick);
                }

                if (batch.Count > 0)
                {
                    await FlushAsync(batch, stoppingToken);
                    batch.Clear();
                    continue;
                }

                var nextTick = await _channel.Reader.ReadAsync(stoppingToken);
                batch.Add(nextTick);

                using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timerCts.CancelAfter(TimeSpan.FromMilliseconds(_options.FlushIntervalMs));

                try
                {
                    while (batch.Count < _options.BatchSize)
                    {
                        var extraTick = await _channel.Reader.ReadAsync(timerCts.Token);
                        batch.Add(extraTick);
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    await FlushAsync(batch, stoppingToken);
                    batch.Clear();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            await FlushRemainingBatchOnShutdownAsync(batch);
        }
    }

    private async Task FlushAsync(IReadOnlyCollection<NormalizedTick> batch, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var persisted = await _persister.PersistAsync(batch, cancellationToken);
        if (!persisted)
        {
            return;
        }

        await _dispatcher.DispatchAsync(batch, cancellationToken);

        _logger.LogDebug(
            "Flushed {Count} ticks in {DurationMs} ms.",
            batch.Count,
            (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds);

        var count = _channel.Reader.Count;
        var threshold = _options.WarningThreshold();
        if (count >= threshold)
        {
            _logger.LogWarning(
                "Channel utilization at {Pct:F0}% ({Count}/{Capacity}). Consider increasing ChannelCapacity or reducing tick rate.",
                count * 100.0 / _options.ChannelCapacity,
                count,
                _options.ChannelCapacity);
        }
    }

    private async Task FlushRemainingBatchOnShutdownAsync(List<NormalizedTick> batch)
    {
        if (batch.Count == 0)
        {
            return;
        }

        using var shutdownFlushCts = new CancellationTokenSource(ShutdownFlushTimeout);
        _logger.LogInformation("Flushing remaining {Count} ticks before shutdown.", batch.Count);

        try
        {
            await FlushAsync(batch, shutdownFlushCts.Token);
            batch.Clear();
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Timed out while flushing the final batch during shutdown.");
        }
    }
}
