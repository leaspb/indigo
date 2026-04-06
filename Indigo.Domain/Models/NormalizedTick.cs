namespace Indigo.Domain.Models;

public sealed record NormalizedTick(
    string Source,
    string Ticker,
    decimal Price,
    decimal Volume,
    DateTimeOffset ExchangeTimestamp,
    DateTimeOffset ReceivedAt,
    string RawPayload);
