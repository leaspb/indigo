using Indigo.Application.Abstractions;
using Indigo.Application.Services;
using Indigo.Domain.Models;
using System.Threading.Channels;

namespace Indigo.Worker.HostedServices;

/// <summary>
/// Hosted service that manages all exchange WebSocket streams and processes ticks through the pipeline.
/// </summary>
public sealed class ExchangeHostedService : BackgroundService
{
    private const int ThroughputLogSampleEveryNthTick = 10;
    private const int ThroughputRollingWindowSeconds = 10;

    private readonly IEnumerable<IExchangeClient> _exchanges;
    private readonly TickPipeline _tickPipeline;
    private readonly ITickPublisher _tickPublisher;
    private readonly ILogger<ExchangeHostedService> _logger;
    private readonly ThroughputTracker _throughputTracker;
    private readonly TimeSpan _throughputLogInterval;
    private long _processedCount;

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
        _throughputTracker = new ThroughputTracker(
            _throughputLogInterval,
            TimeSpan.FromSeconds(ThroughputRollingWindowSeconds),
            timeProvider,
            logger);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tasks = _exchanges.Select(exchange => RunExchangeAsync(exchange, stoppingToken)).ToArray();
        var throughputTask = LogThroughputLoopAsync(stoppingToken);
        await Task.WhenAll(tasks.Append(throughputTask));
    }

    private async Task RunExchangeAsync(IExchangeClient exchange, CancellationToken cancellationToken)
    {
        var statusChannel = Channel.CreateUnbounded<ExchangeStatusChangedEvent>();
        void OnStatusChanged(ExchangeStatusChangedEvent statusChangedEvent) => statusChannel.Writer.TryWrite(statusChangedEvent);
        exchange.StatusChanged += OnStatusChanged;
        var statusRelayTask = RelayExchangeStatusesAsync(statusChannel.Reader, cancellationToken);

        try
        {
            await foreach (var rawTick in exchange.StreamAsync(cancellationToken))
            {
                try
                {
                    if (await _tickPipeline.ProcessAsync(rawTick, cancellationToken))
                    {
                        var count = Interlocked.Increment(ref _processedCount);
                        _throughputTracker.RecordTick(count);

                        if (count % ThroughputLogSampleEveryNthTick == 0)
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
            exchange.StatusChanged -= OnStatusChanged;
            statusChannel.Writer.TryComplete();
            await statusRelayTask;
        }
    }

    private async Task LogThroughputLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_throughputLogInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                _throughputTracker.TryLog();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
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
            _logger.LogWarning(ex, "Failed to publish exchange status for {Source}.", statusChangedEvent.Source);
        }
    }

    private async Task RelayExchangeStatusesAsync(
        ChannelReader<ExchangeStatusChangedEvent> reader,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var statusChangedEvent in reader.ReadAllAsync(cancellationToken))
            {
                await TryPublishExchangeStatusAsync(statusChangedEvent, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}
