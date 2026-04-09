using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace Indigo.Worker.HostedServices;

public sealed class BatchWriterService : BackgroundService
{
    private readonly Channel<NormalizedTick> _channel;
    private readonly ITickRepository _repository;
    private readonly ITickCache _tickCache;
    private readonly ITickPublisher _tickPublisher;
    private readonly PipelineOptions _options;
    private readonly ILogger<BatchWriterService> _logger;
    private readonly ResiliencePipeline _retryPipeline;

    public BatchWriterService(
        Channel<NormalizedTick> channel,
        ITickRepository repository,
        ITickCache tickCache,
        ITickPublisher tickPublisher,
        IOptions<PipelineOptions> options,
        ILogger<BatchWriterService> logger)
    {
        _channel = channel;
        _repository = repository;
        _tickCache = tickCache;
        _tickPublisher = tickPublisher;
        _options = options.Value;
        _logger = logger;

        var builder = new ResiliencePipelineBuilder();

        if (_options.BatchWriterRetryCount >= 1)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = _options.BatchWriterRetryCount,
                Delay = TimeSpan.FromSeconds(1),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    _logger.LogWarning(
                        args.Outcome.Exception,
                        "BulkInsertAsync attempt {Attempt} failed. Retrying...",
                        args.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                }
            });
        }

        _retryPipeline = builder.Build();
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

        try
        {
            await _retryPipeline.ExecuteAsync(async ct =>
            {
                await _repository.BulkInsertAsync(batch, ct);
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "BulkInsertAsync failed after {RetryCount} retries. Dropping batch of {Count} ticks. Ingestion continues.",
                _options.BatchWriterRetryCount,
                batch.Count);
            // Do NOT rethrow — pipeline must not stall
        }

        var postInsertTasks = batch.Select(async tick =>
        {
            try
            {
                await _tickCache.SetLatestAsync(tick, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to cache latest tick for {Source}:{Ticker}.",
                    tick.Source,
                    tick.Ticker);
            }

            try
            {
                await _tickPublisher.PublishTickAsync(tick, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to publish tick for {Source}:{Ticker}.",
                    tick.Source,
                    tick.Ticker);
            }
        }).ToArray();

        await Task.WhenAll(postInsertTasks);

        _logger.LogDebug(
            "Flushed {Count} ticks in {DurationMs} ms.",
            batch.Count,
            (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds);

        var count = _channel.Reader.Count;
        var threshold = (int)(_options.ChannelCapacity * _options.ChannelWarnThresholdPercent / 100.0);
        if (count >= threshold)
        {
            _logger.LogWarning(
                "Channel utilization at {Pct}% ({Count}/{Capacity}). Consider increasing ChannelCapacity or reducing tick rate.",
                count * 100 / _options.ChannelCapacity,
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

        using var shutdownFlushCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
