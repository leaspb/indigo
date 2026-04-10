using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Models;
using Indigo.Tests.Helpers;
using Indigo.Worker.HostedServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Indigo.Tests.Worker;

public sealed class ExchangeHostedServiceTests
{
    [Fact]
    public async Task StartAsync_WhenInitialStatusPublishFails_StillConsumesExchangeStream()
    {
        var exchange = new TestExchangeClient("Binance", [CreateRawTick()]);
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new ThrowingStatusPublisher(failInitialStatus: true, failFinalStatus: false);
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService([exchange], tickPipeline, publisher, logger);

        await service.StartAsync(CancellationToken.None);
        var writtenTick = await WaitForTickAsync(channel, TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("BTC-USDT", writtenTick.Ticker);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("exchange status", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StopAsync_WhenFinalStatusPublishFails_LogsWarningWithoutUnhandledException()
    {
        var exchange = new TestExchangeClient("Binance", [CreateRawTick()]);
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new ThrowingStatusPublisher(failInitialStatus: false, failFinalStatus: true);
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService([exchange], tickPipeline, publisher, logger);

        await service.StartAsync(CancellationToken.None);
        _ = await WaitForTickAsync(channel, TimeSpan.FromSeconds(2));

        var exception = await Record.ExceptionAsync(() => service.StopAsync(CancellationToken.None));

        Assert.Null(exception);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("exchange status", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_LogsThroughputAtConfiguredInterval()
    {
        var ticks = Enumerable.Range(0, 24).Select(index => CreateRawTick(index + 1)).ToArray();
        var exchange = new DelayedExchangeClient("Binance", ticks, TimeSpan.FromMilliseconds(10));
        var channel = Channel.CreateBounded<NormalizedTick>(64);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new ThrowingStatusPublisher(failInitialStatus: false, failFinalStatus: false);
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService(
            [exchange],
            tickPipeline,
            publisher,
            logger,
            throughputLogInterval: TimeSpan.FromMilliseconds(40));

        await service.StartAsync(CancellationToken.None);
        await WaitForLogAsync(
            logger,
            entry => entry.Message.Contains("ticks/sec", StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Information &&
                     entry.Message.Contains("ticks/sec", StringComparison.OrdinalIgnoreCase) &&
                     entry.Message.Contains("total", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_WhenStreamGoesIdle_ContinuesLoggingThroughput()
    {
        var exchange = new IdleAfterTicksExchangeClient(
            "Binance",
            [CreateRawTick(1), CreateRawTick(2)],
            TimeSpan.FromMilliseconds(10));
        var channel = Channel.CreateBounded<NormalizedTick>(16);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new ThrowingStatusPublisher(failInitialStatus: false, failFinalStatus: false);
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService(
            [exchange],
            tickPipeline,
            publisher,
            logger,
            throughputLogInterval: TimeSpan.FromMilliseconds(40));

        await service.StartAsync(CancellationToken.None);
        await WaitForLogCountAsync(
            logger,
            entry => entry.Message.Contains("ticks/sec", StringComparison.OrdinalIgnoreCase),
            3,
            TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        var throughputRates = logger.Entries
            .Where(entry => entry.Level == LogLevel.Information &&
                            entry.Message.Contains("ticks/sec", StringComparison.OrdinalIgnoreCase))
            .Select(entry => ExtractRate(entry.Message))
            .ToArray();

        Assert.True(throughputRates.Length >= 3);
        Assert.True(throughputRates[^1] < throughputRates[0], "Expected rolling throughput to decay while the stream stays idle.");
    }

    [Fact]
    public async Task ExecuteAsync_WhenTickProcessingThrows_LogsWarningAndContinues()
    {
        var exchange = new ThrowsOnFirstParseExchangeClient("Binance", [CreateRawTick(1), CreateRawTick(2)]);
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new ThrowingStatusPublisher(failInitialStatus: false, failFinalStatus: false);
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService([exchange], tickPipeline, publisher, logger);

        await service.StartAsync(CancellationToken.None);
        var writtenTick = await WaitForTickAsync(channel, TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("BTC-USDT", writtenTick.Ticker);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning &&
                     entry.Message.Contains("process raw tick", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExecuteAsync_PublishesStatusesReportedByExchangeClient()
    {
        var exchange = new StatusSequenceExchangeClient("Binance", [CreateRawTick()]);
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var tickPipeline = CreatePipeline(exchange, channel);
        var publisher = new RecordingTickPublisher();
        var logger = new ListLogger<ExchangeHostedService>();
        using var service = new ExchangeHostedService([exchange], tickPipeline, publisher, logger);

        await service.StartAsync(CancellationToken.None);
        _ = await WaitForTickAsync(channel, TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        Assert.Collection(
            publisher.ExchangeStatuses,
            status =>
            {
                Assert.Equal("Binance", status.Source);
                Assert.True(status.IsConnected);
            },
            status =>
            {
                Assert.Equal("Binance", status.Source);
                Assert.False(status.IsConnected);
            },
            status =>
            {
                Assert.Equal("Binance", status.Source);
                Assert.True(status.IsConnected);
            },
            status =>
            {
                Assert.Equal("Binance", status.Source);
                Assert.False(status.IsConnected);
            });
    }

    private static RawTick CreateRawTick(int sequence = 1) =>
        new(
            "Binance",
            $"{{\"data\":{{\"s\":\"BTCUSDT\",\"p\":\"{sequence}.0\",\"q\":\"1.0\",\"T\":{1710000000123 + sequence}}}}}",
            DateTimeOffset.UtcNow);

    private static TickPipeline CreatePipeline(IExchangeClient exchange, Channel<NormalizedTick> channel)
    {
        return new TickPipeline(
            new NormalizationService(
                [exchange],
                [new ConfigExchangeSymbolMapper("Binance", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["BTCUSDT"] = "BTC-USDT"
                })],
                Microsoft.Extensions.Logging.Abstractions.NullLogger<NormalizationService>.Instance),
            new Dictionary<string, DedupWindow>(StringComparer.OrdinalIgnoreCase)
            {
                ["Binance"] = new(8)
            },
            channel,
            Options.Create(new PipelineOptions
            {
                ChannelCapacity = 8,
                ChannelWarnThresholdPercent = 80,
                DedupWindowSize = 8
            }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TickPipeline>.Instance);
    }

    private static async Task<NormalizedTick> WaitForTickAsync(Channel<NormalizedTick> channel, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        return await channel.Reader.ReadAsync(cts.Token);
    }

    private static Task WaitForLogAsync(
        ListLogger<ExchangeHostedService> logger,
        Func<CapturedLogEntry, bool> predicate,
        TimeSpan timeout)
        => TestHelpers.PollUntilAsync(
            () => logger.Entries.Any(predicate),
            timeout);

    private static Task WaitForLogCountAsync(
        ListLogger<ExchangeHostedService> logger,
        Func<CapturedLogEntry, bool> predicate,
        int expectedCount,
        TimeSpan timeout)
        => TestHelpers.PollUntilAsync(
            () => logger.Entries.Count(predicate) >= expectedCount,
            timeout);

    private static double ExtractRate(string message)
    {
        const string prefix = "Current throughput: ";
        const string suffix = " ticks/sec";
        var start = message.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        var end = message.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);

        Assert.True(start >= 0 && end > start, $"Unexpected throughput log format: {message}");
        var value = message.Substring(start + prefix.Length, end - start - prefix.Length);
        return double.Parse(value, CultureInfo.InvariantCulture);
    }
}
