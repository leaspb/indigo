using System.Collections.Concurrent;
using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Indigo.Worker.HostedServices;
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
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == firstTick.Ticker);
        Assert.Contains(cache.StoredTicks, tick => tick.Ticker == secondTick.Ticker);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("failed after", StringComparison.OrdinalIgnoreCase));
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

    private sealed class SequencedRepository : ITickRepository
    {
        private readonly Queue<Func<IReadOnlyCollection<NormalizedTick>, Exception?>> _behaviors;

        public SequencedRepository(params Func<IReadOnlyCollection<NormalizedTick>, Exception?>[] behaviors)
        {
            _behaviors = new Queue<Func<IReadOnlyCollection<NormalizedTick>, Exception?>>(behaviors);
        }

        public int AttemptCount { get; private set; }

        public Task SeedSourcesAsync(IEnumerable<string> sourceNames, CancellationToken cancellationToken) => Task.CompletedTask;

        public IReadOnlyDictionary<string, int> GetSourceIdMap() => new Dictionary<string, int>();

        public Task BulkInsertAsync(IReadOnlyCollection<NormalizedTick> ticks, CancellationToken cancellationToken)
        {
            AttemptCount++;

            if (_behaviors.Count > 0)
            {
                var exception = _behaviors.Dequeue().Invoke(ticks);
                if (exception is not null)
                {
                    throw exception;
                }
            }

            return Task.CompletedTask;
        }
    }

    private sealed class RecordingTickCache : ITickCache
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

    private sealed class RecordingTickPublisher : ITickPublisher
    {
        public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class ThrowingTickCache : ITickCache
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

    private sealed class ThrowingTickPublisher : ITickPublisher
    {
        private readonly string _tickerToThrow;

        public ThrowingTickPublisher(string tickerToThrow)
        {
            _tickerToThrow = tickerToThrow;
        }

        public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken)
        {
            if (tick.Ticker == _tickerToThrow)
            {
                throw new InvalidOperationException("publisher unavailable");
            }

            return Task.CompletedTask;
        }

        public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
            => Task.CompletedTask;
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
}
