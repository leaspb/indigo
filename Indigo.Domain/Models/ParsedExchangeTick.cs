namespace Indigo.Domain.Models;

public sealed record ParsedExchangeTick(
    string SourceSymbol,
    decimal Price,
    decimal Volume,
    DateTimeOffset ExchangeTimestamp);
