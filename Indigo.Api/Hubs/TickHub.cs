using Microsoft.AspNetCore.SignalR;

namespace Indigo.Api.Hubs;

public sealed class TickHub : Hub
{
    /// <summary>Event name for normalized tick messages forwarded to all connected clients.</summary>
    public const string OnTick = "OnTick";

    /// <summary>Event name for exchange connection-state change messages forwarded to all connected clients.</summary>
    public const string OnExchangeStatus = "OnExchangeStatus";
}
