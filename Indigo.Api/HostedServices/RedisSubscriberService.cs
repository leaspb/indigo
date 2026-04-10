using System.Text.Json;
using Indigo.Api.Hubs;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;

namespace Indigo.Api.HostedServices;

public sealed class RedisSubscriberService : BackgroundService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IHubContext<TickHub> _hubContext;
    private readonly ILogger<RedisSubscriberService> _logger;

    public RedisSubscriberService(
        IConnectionMultiplexer redis,
        IHubContext<TickHub> hubContext,
        ILogger<RedisSubscriberService> logger)
    {
        _redis = redis;
        _hubContext = hubContext;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var subscriber = _redis.GetSubscriber();

        await SubscribeAndForwardAsync<NormalizedTick>(
            subscriber, RedisChannels.Ticks, TickHub.OnTick, stoppingToken);

        await SubscribeAndForwardAsync<ExchangeStatusChangedEvent>(
            subscriber, RedisChannels.ExchangeStatus, TickHub.OnExchangeStatus, stoppingToken);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task SubscribeAndForwardAsync<T>(
        ISubscriber subscriber,
        string channel,
        string eventName,
        CancellationToken cancellationToken)
    {
        await subscriber.SubscribeAsync(RedisChannel.Literal(channel), async (_, payload) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<T>(payload!);
                if (message is not null)
                {
                    await _hubContext.Clients.All.SendAsync(eventName, message, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to process Redis message on channel {Channel}.", channel);
            }
        });
    }
}
