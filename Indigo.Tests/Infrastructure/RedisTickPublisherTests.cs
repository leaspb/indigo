using System.Text.Json;
using Indigo.Domain.Models;
using Indigo.Infrastructure.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using StackExchange.Redis;

namespace Indigo.Tests.Infrastructure;

public sealed class RedisTickPublisherTests
{
    [Fact]
    public async Task PublishTickAsync_PublishesSerializedTickToTicksChannel()
    {
        var subscriber = Substitute.For<ISubscriber>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetSubscriber(Arg.Any<object?>()).Returns(subscriber);
        var publisher = new RedisTickPublisher(redis, NullLogger<RedisTickPublisher>.Instance);
        var tick = new NormalizedTick("Binance", "BTC-USDT", 1m, 1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");

        await publisher.PublishTickAsync(tick, CancellationToken.None);

        var call = subscriber.ReceivedCalls().Single(receivedCall => receivedCall.GetMethodInfo().Name == nameof(ISubscriber.PublishAsync));
        Assert.Equal(RedisChannel.Literal("ticks"), (RedisChannel)call.GetArguments()[0]!);
        var payload = call.GetArguments()[1]?.ToString();
        Assert.NotNull(payload);
        Assert.Equal("BTC-USDT", JsonSerializer.Deserialize<NormalizedTick>(payload)!.Ticker);
    }

    [Fact]
    public async Task PublishExchangeStatusAsync_PublishesSerializedStatusToExchangeStatusChannel()
    {
        var subscriber = Substitute.For<ISubscriber>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetSubscriber(Arg.Any<object?>()).Returns(subscriber);
        var publisher = new RedisTickPublisher(redis, NullLogger<RedisTickPublisher>.Instance);
        var status = new ExchangeStatusChangedEvent("Binance", true, DateTimeOffset.UtcNow);

        await publisher.PublishExchangeStatusAsync(status, CancellationToken.None);

        var call = subscriber.ReceivedCalls().Single(receivedCall => receivedCall.GetMethodInfo().Name == nameof(ISubscriber.PublishAsync));
        Assert.Equal(RedisChannel.Literal("exchange-status"), (RedisChannel)call.GetArguments()[0]!);
        var payload = call.GetArguments()[1]?.ToString();
        Assert.NotNull(payload);
        Assert.Equal("Binance", JsonSerializer.Deserialize<ExchangeStatusChangedEvent>(payload)!.Source);
    }
}
