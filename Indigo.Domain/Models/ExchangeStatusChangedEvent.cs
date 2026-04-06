namespace Indigo.Domain.Models;

public sealed record ExchangeStatusChangedEvent(
    string Source,
    bool IsConnected,
    DateTimeOffset Timestamp);
