using Indigo.Application.Abstractions;
using Indigo.Application.Services;
using Indigo.Domain.Models;

namespace Indigo.Worker.HostedServices;

/// <summary>
/// Hosted service that manages all exchange WebSocket streams and processes ticks through the pipeline.
/// </summary>
public sealed class ExchangeHostedService : BackgroundService
{
    private readonly IEnumerable<IExchangeClient> _exchanges;
    private readonly TickPipeline _tickPipeline;
    private readonly ITickPublisher _tickPublisher;
    private readonly ILogger<ExchangeHostedService> _logger;
    private readonly TimeSpan _throughputLogInterval;
    private readonly TimeSpan _throughputRollingWindow;
    private readonly TimeProvider _timeProvider;
    private readonly object _throughputLock = new();
    private readonly Queue<ThroughputSample> _throughputSamples = new();
    private long _processedCount;
    private long _lastThroughputCount;
    private DateTimeOffset _lastThroughputLoggedAt;

    public ExchangeHostedService(
        IEnumerable<IExchangeClient> exchanges,
        TickPipeline tickPipeline,
        ITickPublisher tickPublisher,
        ILogger<ExchangeHostedService> logger,
        TimeSpan? throughputLogInterval = null,
        TimeProvider? timeProvider = null)
    {
        _exchanges = exchanges;
        _tickPipeline = tickPipeline;
        _tickPublisher = tickPublisher;
        _logger = logger;
        _throughputLogInterval = throughputLogInterval ?? TimeSpan.FromSeconds(1);
        _throughputRollingWindow = TimeSpan.FromSeconds(10);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lastThroughputLoggedAt = _timeProvider.GetUtcNow();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tasks = _exchanges.Select(exchange => RunExchangeAsync(exchange, stoppingToken)).ToArray();
        var throughputTask = LogThroughputLoopAsync(stoppingToken);
        await Task.WhenAll(tasks.Append(throughputTask));
    }

    private async Task RunExchangeAsync(IExchangeClient exchange, CancellationToken cancellationToken)
    {
        await TryPublishExchangeStatusAsync(
            new ExchangeStatusChangedEvent(exchange.Name, true, _timeProvider.GetUtcNow()),
            cancellationToken);

        try
        {
            await foreach (var rawTick in exchange.StreamAsync(cancellationToken))
            {
                try
                {
                    if (await _tickPipeline.ProcessAsync(rawTick, cancellationToken))
                    {
                        var count = Interlocked.Increment(ref _processedCount);
                        if (count % 10 == 0)
                        {
                            _logger.LogInformation("Processed ticks so far: {Count}", count);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to process raw tick from {Source}. Continuing stream supervision.", exchange.Name);
                }
            }
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                await TryPublishExchangeStatusAsync(
                    new ExchangeStatusChangedEvent(exchange.Name, false, _timeProvider.GetUtcNow()),
                    cancellationToken);
            }
        }
    }

    private async Task LogThroughputLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_throughputLogInterval, _timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                LogCurrentThroughput();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void LogCurrentThroughput()
    {
        var currentCount = Interlocked.Read(ref _processedCount);
        var now = _timeProvider.GetUtcNow();

        lock (_throughputLock)
        {
            var elapsed = now - _lastThroughputLoggedAt;
            if (elapsed < _throughputLogInterval)
            {
                return;
            }

            var processedSinceLastLog = currentCount - _lastThroughputCount;
            _throughputSamples.Enqueue(new ThroughputSample(now, processedSinceLastLog, elapsed.TotalSeconds));

            while (_throughputSamples.Count > 0 &&
                   now - _throughputSamples.Peek().Timestamp > _throughputRollingWindow)
            {
                _throughputSamples.Dequeue();
            }

            var windowTicks = _throughputSamples.Sum(sample => sample.ProcessedCount);
            var windowSeconds = _throughputSamples.Sum(sample => sample.ElapsedSeconds);
            var rate = windowSeconds <= 0
                ? 0
                : windowTicks / windowSeconds;

            _logger.LogInformation(
                "Current throughput: {Rate:F2} ticks/sec (total {Count}).",
                rate,
                currentCount);

            _lastThroughputCount = currentCount;
            _lastThroughputLoggedAt = now;
        }
    }

    private async Task TryPublishExchangeStatusAsync(
        ExchangeStatusChangedEvent statusChangedEvent,
        CancellationToken cancellationToken)
    {
        try
        {
            await _tickPublisher.PublishExchangeStatusAsync(statusChangedEvent, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish exchange status for {Source}.",
                statusChangedEvent.Source);
        }
    }

    private sealed record ThroughputSample(DateTimeOffset Timestamp, long ProcessedCount, double ElapsedSeconds);
}
