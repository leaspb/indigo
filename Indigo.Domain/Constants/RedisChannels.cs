namespace Indigo.Domain.Constants;

/// <summary>
/// Redis channel names used for pub/sub between worker and API.
/// </summary>
public static class RedisChannels
{
    public const string Ticks = "ticks";
    public const string ExchangeStatus = "exchange-status";
}
