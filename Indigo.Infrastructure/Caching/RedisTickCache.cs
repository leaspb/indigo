using System.Text.Json;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Indigo.Infrastructure.Caching;

public sealed class RedisTickCache : ITickCache
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _database;
    private readonly ILogger<RedisTickCache> _logger;

    public RedisTickCache(
        IConnectionMultiplexer redis,
        ILogger<RedisTickCache> logger)
    {
        _redis = redis;
        _database = redis.GetDatabase();
        _logger = logger;
    }

    public async Task SetLatestAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = $"tick:latest:{tick.Source}:{tick.Ticker}";
        var json = JsonSerializer.Serialize(tick);
        await _database.StringSetAsync(key, json);
        _logger.LogTrace("Cached latest tick for {Source}:{Ticker}.", tick.Source, tick.Ticker);
    }

    public async Task<IReadOnlyCollection<NormalizedTick>> GetAllLatestAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var endpoints = _redis.GetEndPoints();
        if (endpoints.Length == 0)
        {
            return Array.Empty<NormalizedTick>();
        }

        var server = _redis.GetServer(endpoints[0]);
        var keys = server.Keys(pattern: "tick:latest:*").ToArray();
        if (keys.Length == 0)
        {
            return Array.Empty<NormalizedTick>();
        }

        var values = await _database.StringGetAsync(keys);
        var ticks = new List<NormalizedTick>(values.Length);
        foreach (var value in values)
        {
            if (!value.HasValue)
            {
                continue;
            }

            try
            {
                var tick = JsonSerializer.Deserialize<NormalizedTick>(value!);
                if (tick is not null)
                {
                    ticks.Add(tick);
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to deserialize cached tick payload.");
            }
        }

        return ticks;
    }
}
