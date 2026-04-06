using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Models;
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

    private sealed class TestExchangeClient : IExchangeClient
    {
        private readonly IReadOnlyCollection<RawTick> _ticks;

        public TestExchangeClient(string name, IReadOnlyCollection<RawTick> ticks)
        {
            Name = name;
            _ticks = ticks;
        }

        public string Name { get; }

        public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var tick in _ticks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return tick;
                await Task.Yield();
            }
        }

        public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        {
            return TryParse(rawTick, out parsedTick);
        }
    }

    private sealed class DelayedExchangeClient : IExchangeClient
    {
        private readonly IReadOnlyCollection<RawTick> _ticks;
        private readonly TimeSpan _delay;

        public DelayedExchangeClient(string name, IReadOnlyCollection<RawTick> ticks, TimeSpan delay)
        {
            Name = name;
            _ticks = ticks;
            _delay = delay;
        }

        public string Name { get; }

        public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var tick in _ticks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return tick;
                await Task.Delay(_delay, cancellationToken);
            }
        }

        public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        {
            return TryParse(rawTick, out parsedTick);
        }
    }

    private sealed class IdleAfterTicksExchangeClient : IExchangeClient
    {
        private readonly IReadOnlyCollection<RawTick> _ticks;
        private readonly TimeSpan _delay;

        public IdleAfterTicksExchangeClient(string name, IReadOnlyCollection<RawTick> ticks, TimeSpan delay)
        {
            Name = name;
            _ticks = ticks;
            _delay = delay;
        }

        public string Name { get; }

        public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var tick in _ticks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return tick;
                await Task.Delay(_delay, cancellationToken);
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_delay, cancellationToken);
            }
        }

        public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        {
            return TryParse(rawTick, out parsedTick);
        }
    }

    private sealed class ThrowingStatusPublisher : ITickPublisher
    {
        private readonly bool _failInitialStatus;
        private readonly bool _failFinalStatus;
        private int _statusPublishCount;

        public ThrowingStatusPublisher(bool failInitialStatus, bool failFinalStatus)
        {
            _failInitialStatus = failInitialStatus;
            _failFinalStatus = failFinalStatus;
        }

        public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
        {
            _statusPublishCount++;

            if (_statusPublishCount == 1 && _failInitialStatus)
            {
                throw new InvalidOperationException("initial status publish failed");
            }

            if (_statusPublishCount > 1 && _failFinalStatus)
            {
                throw new InvalidOperationException("final status publish failed");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ThrowsOnFirstParseExchangeClient : IExchangeClient
    {
        private readonly IReadOnlyList<RawTick> _ticks;
        private int _parseAttemptCount;

        public ThrowsOnFirstParseExchangeClient(string name, IReadOnlyList<RawTick> ticks)
        {
            Name = name;
            _ticks = ticks;
        }

        public string Name { get; }

        public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var tick in _ticks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return tick;
                await Task.Yield();
            }
        }

        public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        {
            if (Interlocked.Increment(ref _parseAttemptCount) == 1)
            {
                throw new InvalidOperationException("synthetic parse failure");
            }

            return TryParse(rawTick, out parsedTick);
        }
    }

    private static bool TryParse(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        using var document = JsonDocument.Parse(rawTick.RawPayload);
        var data = document.RootElement.GetProperty("data");
        parsedTick = new ParsedExchangeTick(
            data.GetProperty("s").GetString()!,
            decimal.Parse(data.GetProperty("p").GetString()!, CultureInfo.InvariantCulture),
            decimal.Parse(data.GetProperty("q").GetString()!, CultureInfo.InvariantCulture),
            DateTimeOffset.FromUnixTimeMilliseconds(data.GetProperty("T").GetInt64()));
        return true;
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
        }

        public sealed record LogEntry(LogLevel Level, string Message);

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }

    private static async Task WaitForLogAsync(
        ListLogger<ExchangeHostedService> logger,
        Func<ListLogger<ExchangeHostedService>.LogEntry, bool> predicate,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (logger.Entries.Any(predicate))
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Expected log entry was not observed. Entries: {string.Join(" | ", logger.Entries.Select(entry => entry.Message))}");
    }

    private static async Task WaitForLogCountAsync(
        ListLogger<ExchangeHostedService> logger,
        Func<ListLogger<ExchangeHostedService>.LogEntry, bool> predicate,
        int expectedCount,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (logger.Entries.Count(predicate) >= expectedCount)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Expected {expectedCount} matching log entries. Entries: {string.Join(" | ", logger.Entries.Select(entry => entry.Message))}");
    }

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
