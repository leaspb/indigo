using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Indigo.Worker.HostedServices;
using Indigo.Tests.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Indigo.Tests.Worker;

public sealed class BatchWriterServiceTests
{
    [Fact]
    public async Task ExecuteAsync_ContinuesAfterRetriesAreExhausted()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var firstTick = CreateTick("BTC-USDT", 1m);
        var secondTick = CreateTick("ETH-USDT", 2m);
        var repository = new SequencedRepository(
            _ => new InvalidOperationException("first batch failed"),
            _ => new InvalidOperationException("first batch failed"),
            _ => new InvalidOperationException("first batch failed"),
            _ => null);
        var cache = new RecordingTickCache();
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 1,
                FlushIntervalMs = 25,
                BatchWriterRetryCount = 2,
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80
            }),
            logger);

        await service.StartAsync(CancellationToken.None);

        await channel.Writer.WriteAsync(firstTick);
        await channel.Writer.WriteAsync(secondTick);

        await cache.WaitForTickerAsync(secondTick.Ticker, TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(4, repository.AttemptCount);
        Assert.DoesNotContain(cache.StoredTicks, tick => tick.Ticker == firstTick.Ticker);
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == secondTick.Ticker);
        Assert.DoesNotContain(publisher.PublishedTicks, tick => tick.Ticker == firstTick.Ticker);
        Assert.Contains(publisher.PublishedTicks, tick => tick.Ticker == secondTick.Ticker);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("failed after", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_WhenDatabaseWriteFailsAfterRetries_DoesNotCacheOrPublishDroppedBatch()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var failedTick = CreateTick("BTC-USDT", 1m);
        var repository = new SequencedRepository(
            _ => new InvalidOperationException("batch failed"),
            _ => new InvalidOperationException("batch failed"),
            _ => new InvalidOperationException("batch failed"));
        var cache = new RecordingTickCache();
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 1,
                FlushIntervalMs = 25,
                BatchWriterRetryCount = 2,
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80
            }),
            logger);

        await service.StartAsync(CancellationToken.None);
        await channel.Writer.WriteAsync(failedTick);
        await WaitForLogAsync(
            logger,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains("dropping batch", StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(3, repository.AttemptCount);
        Assert.DoesNotContain(cache.StoredTicks, tick => tick.Ticker == failedTick.Ticker);
        Assert.DoesNotContain(publisher.PublishedTicks, tick => tick.Ticker == failedTick.Ticker);
    }

    [Fact]
    public async Task ExecuteAsync_LogsWarning_WhenChannelUtilizationStaysAboveThresholdAfterFlush()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(4)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var repository = new SequencedRepository(_ => null, _ => null, _ => null);
        var cache = new RecordingTickCache();
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 1,
                FlushIntervalMs = 25,
                BatchWriterRetryCount = 0,
                ChannelCapacity = 4,
                ChannelWarnThresholdPercent = 50
            }),
            logger);

        await service.StartAsync(CancellationToken.None);

        await channel.Writer.WriteAsync(CreateTick("BTC-USDT", 1m));
        await channel.Writer.WriteAsync(CreateTick("ETH-USDT", 2m));
        await channel.Writer.WriteAsync(CreateTick("SOL-USDT", 3m));

        await cache.WaitForCountAsync(1, TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("channel utilization", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_WhenCacheThrows_LogsWarningAndContinuesProcessing()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var repository = new SequencedRepository(_ => null, _ => null);
        var cache = new ThrowingTickCache("BTC-USDT");
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 1,
                FlushIntervalMs = 25,
                BatchWriterRetryCount = 0,
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80
            }),
            logger);

        await service.StartAsync(CancellationToken.None);
        await channel.Writer.WriteAsync(CreateTick("BTC-USDT", 1m));
        await channel.Writer.WriteAsync(CreateTick("ETH-USDT", 2m));

        await cache.WaitForTickerAsync("ETH-USDT", TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(2, repository.AttemptCount);
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == "ETH-USDT");
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("cache latest tick", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_WhenPublisherThrows_LogsWarningAndContinuesProcessing()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var repository = new SequencedRepository(_ => null, _ => null);
        var cache = new RecordingTickCache();
        var publisher = new ThrowingTickPublisher("BTC-USDT");
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 1,
                FlushIntervalMs = 25,
                BatchWriterRetryCount = 0,
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80
            }),
            logger);

        await service.StartAsync(CancellationToken.None);
        await channel.Writer.WriteAsync(CreateTick("BTC-USDT", 1m));
        await channel.Writer.WriteAsync(CreateTick("ETH-USDT", 2m));

        await cache.WaitForTickerAsync("ETH-USDT", TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(2, repository.AttemptCount);
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == "BTC-USDT");
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == "ETH-USDT");
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("publish tick", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_WhenStoppingWithBufferedBatch_FlushesRemainingTicks()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var repository = new SequencedRepository(_ => null);
        var cache = new RecordingTickCache();
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<BatchWriterService>();
        using var service = new BatchWriterService(
            channel,
            repository,
            cache,
            publisher,
            Options.Create(new PipelineOptions
            {
                BatchSize = 10,
                FlushIntervalMs = 30_000,
                BatchWriterRetryCount = 0,
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80
            }),
            logger);

        await service.StartAsync(CancellationToken.None);
        await channel.Writer.WriteAsync(CreateTick("BTC-USDT", 1m));

        await service.StopAsync(CancellationToken.None);

        Assert.Equal(1, repository.AttemptCount);
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == "BTC-USDT");
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Information &&
                     entry.Message.Contains("remaining", StringComparison.OrdinalIgnoreCase));
    }

    private static NormalizedTick CreateTick(string ticker, decimal price) =>
        new("Binance", ticker, price, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, """{"p":"1"}""");

    private static Task WaitForLogAsync(
        ListLogger<BatchWriterService> logger,
        Func<CapturedLogEntry, bool> predicate,
        TimeSpan timeout)
        => TestHelpers.PollUntilAsync(
            () => logger.Entries.Any(predicate),
            timeout);
}
