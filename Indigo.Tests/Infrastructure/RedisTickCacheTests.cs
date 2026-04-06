using System.Text.Json;
using Indigo.Domain.Models;
using Indigo.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using StackExchange.Redis;

namespace Indigo.Tests.Infrastructure;

public sealed class RedisTickCacheTests
{
    [Fact]
    public async Task SetLatestAsync_WritesExpectedRedisKey()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);
        var tick = new NormalizedTick("Binance", "BTC-USDT", 1m, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");

        await cache.SetLatestAsync(tick, CancellationToken.None);

        await database.Received(1).StringSetAsync(
            "tick:latest:Binance:BTC-USDT",
            Arg.Any<RedisValue>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<bool>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task GetAllLatestAsync_ReturnsEmpty_WhenNoRedisEndpointsExist()
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(Substitute.For<IDatabase>());
        redis.GetEndPoints(Arg.Any<bool>()).Returns([]);

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAllLatestAsync_ReturnsEmpty_WhenNoKeysMatchPattern()
    {
        var endpoint = new System.Net.DnsEndPoint("localhost", 6379);
        var database = Substitute.For<IDatabase>();
        var server = Substitute.For<IServer>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        redis.GetEndPoints(Arg.Any<bool>()).Returns([endpoint]);
        redis.GetServer(endpoint, Arg.Any<object?>()).Returns(server);
        server.Keys(Arg.Any<int>(), "tick:latest:*", Arg.Any<int>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CommandFlags>())
            .Returns(Enumerable.Empty<RedisKey>());

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAllLatestAsync_SkipsMalformedCachedPayload_AndReturnsValidTicks()
    {
        var endpoint = new System.Net.DnsEndPoint("localhost", 6379);
        var database = Substitute.For<IDatabase>();
        var server = Substitute.For<IServer>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        redis.GetEndPoints(Arg.Any<bool>()).Returns([endpoint]);
        redis.GetServer(endpoint, Arg.Any<object?>()).Returns(server);

        var keys = new RedisKey[] { "tick:latest:Binance:BTC-USDT", "tick:latest:Bybit:ETH-USDT" };
        server.Keys(Arg.Any<int>(), "tick:latest:*", Arg.Any<int>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CommandFlags>())
            .Returns(keys);

        var validTick = new NormalizedTick("Binance", "BTC-USDT", 1m, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");
        database.StringGetAsync(
                Arg.Is<RedisKey[]>(values => values.Length == 2 &&
                                             values[0] == "tick:latest:Binance:BTC-USDT" &&
                                             values[1] == "tick:latest:Bybit:ETH-USDT"),
                Arg.Any<CommandFlags>())
            .Returns([
                JsonSerializer.Serialize(validTick),
                "{bad-json"
            ]);

        var logger = new CapturingLogger<RedisTickCache>();
        var cache = new RedisTickCache(redis, logger);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Single(result);
        Assert.Equal("BTC-USDT", result.Single().Ticker);
        Assert.Contains(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
        }

        public sealed record LogEntry(Microsoft.Extensions.Logging.LogLevel Level, string Message);

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
