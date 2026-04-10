using System.Text.Json;
using Indigo.Application.Abstractions;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Indigo.Infrastructure.Messaging;

public sealed class RedisTickPublisher : ITickPublisher
{
    private readonly ISubscriber _subscriber;
    private readonly ILogger<RedisTickPublisher> _logger;

    public RedisTickPublisher(
        IConnectionMultiplexer redis,
        ILogger<RedisTickPublisher> logger)
    {
        _subscriber = redis.GetSubscriber();
        _logger = logger;
    }

    public async Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = JsonSerializer.Serialize(tick);
        await _subscriber.PublishAsync(RedisChannel.Literal(RedisChannels.Ticks), json);
        _logger.LogTrace("Published tick for {Source}:{Ticker}.", tick.Source, tick.Ticker);
    }

    public async Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = JsonSerializer.Serialize(statusChangedEvent);
        await _subscriber.PublishAsync(RedisChannel.Literal(RedisChannels.ExchangeStatus), json);
        _logger.LogTrace("Published exchange status for {Source}.", statusChangedEvent.Source);
    }
}
