using System.Text.Json;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Indigo.Infrastructure.Caching;

public sealed class RedisTickCache : ITickCache
{
    private const string LatestTicksHashKey = "ticks:latest";
    private readonly IDatabase _database;
    private readonly ILogger<RedisTickCache> _logger;

    public RedisTickCache(
        IConnectionMultiplexer redis,
        ILogger<RedisTickCache> logger)
    {
        _database = redis.GetDatabase();
        _logger = logger;
    }

    public async Task SetLatestAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var field = $"{tick.Source}:{tick.Ticker}";
        var json = JsonSerializer.Serialize(tick);
        await _database.HashSetAsync(LatestTicksHashKey, field, json);
        _logger.LogTrace("Cached latest tick for {Source}:{Ticker}.", tick.Source, tick.Ticker);
    }

    public async Task<IReadOnlyCollection<NormalizedTick>> GetAllLatestAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = await _database.HashGetAllAsync(LatestTicksHashKey);
        if (entries.Length == 0)
        {
            return Array.Empty<NormalizedTick>();
        }

        var ticks = new List<NormalizedTick>(entries.Length);
        foreach (var entry in entries)
        {
            if (!entry.Value.HasValue)
            {
                continue;
            }

            try
            {
                var tick = JsonSerializer.Deserialize<NormalizedTick>(entry.Value!);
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
