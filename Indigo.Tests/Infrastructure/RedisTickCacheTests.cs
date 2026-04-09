using System.Text.Json;
using Indigo.Domain.Models;
using Indigo.Infrastructure.Caching;
using Indigo.Tests.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using StackExchange.Redis;

namespace Indigo.Tests.Infrastructure;

public sealed class RedisTickCacheTests
{
    [Fact]
    public async Task SetLatestAsync_WritesExpectedHashField()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);
        var tick = new NormalizedTick("Binance", "BTC-USDT", 1m, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");

        await cache.SetLatestAsync(tick, CancellationToken.None);

        await database.Received(1).HashSetAsync(
            "ticks:latest",
            "Binance:BTC-USDT",
            Arg.Any<RedisValue>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>());
    }

    [Fact]
    public async Task GetAllLatestAsync_ReturnsEmpty_WhenSnapshotHashIsMissing()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        database.HashGetAllAsync("ticks:latest", Arg.Any<CommandFlags>()).Returns([]);

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAllLatestAsync_ReturnsEmpty_WhenSnapshotHashHasNoEntries()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        database.HashGetAllAsync("ticks:latest", Arg.Any<CommandFlags>()).Returns([]);

        var cache = new RedisTickCache(redis, NullLogger<RedisTickCache>.Instance);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAllLatestAsync_SkipsMalformedCachedPayload_AndReturnsValidTicks()
    {
        var database = Substitute.For<IDatabase>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);

        var validTick = new NormalizedTick("Binance", "BTC-USDT", 1m, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");
        database.HashGetAllAsync("ticks:latest", Arg.Any<CommandFlags>())
            .Returns([
                new HashEntry("Binance:BTC-USDT", JsonSerializer.Serialize(validTick)),
                new HashEntry("Bybit:ETH-USDT", "{bad-json")
            ]);

        var logger = new ListLogger<RedisTickCache>();
        var cache = new RedisTickCache(redis, logger);

        var result = await cache.GetAllLatestAsync(CancellationToken.None);

        Assert.Single(result);
        Assert.Equal("BTC-USDT", result.Single().Ticker);
        Assert.Contains(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }
}
