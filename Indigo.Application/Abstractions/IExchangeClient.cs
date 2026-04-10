using Indigo.Domain.Models;

namespace Indigo.Application.Abstractions;

/// <summary>
/// Unified exchange client interface combining streaming and parsing responsibilities.
/// </summary>
public interface IExchangeClient
{
    /// <summary>
    /// Unique exchange identifier (e.g., "Binance", "Bybit").
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Raised whenever the underlying exchange connection status changes.
    /// </summary>
    event Action<ExchangeStatusChangedEvent>? StatusChanged;

    /// <summary>
    /// Streams raw tick data from the exchange WebSocket feed.
    /// </summary>
    IAsyncEnumerable<RawTick> StreamAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Parses a raw tick payload into a normalized exchange-specific tick.
    /// Returns false if the message cannot be parsed (invalid format, missing fields, etc.).
    /// </summary>
    bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick);
}
