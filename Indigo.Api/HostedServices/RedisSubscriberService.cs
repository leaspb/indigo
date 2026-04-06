using System.Text.Json;
using Indigo.Api.Hubs;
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

        await subscriber.SubscribeAsync(RedisChannel.Literal("ticks"), async (_, payload) =>
        {
            try
            {
                var tick = JsonSerializer.Deserialize<NormalizedTick>(payload!);
                if (tick is not null)
                {
                    await _hubContext.Clients.All.SendAsync(TickHub.OnTick, tick, CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to process Redis tick payload.");
            }
        });

        await subscriber.SubscribeAsync(RedisChannel.Literal("exchange-status"), async (_, payload) =>
        {
            try
            {
                var status = JsonSerializer.Deserialize<ExchangeStatusChangedEvent>(payload!);
                if (status is not null)
                {
                    await _hubContext.Clients.All.SendAsync(TickHub.OnExchangeStatus, status, CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to process Redis exchange-status payload.");
            }
        });

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
