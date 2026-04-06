namespace Indigo.Domain.Models;

public sealed record RawTick(
    string Source,
    string RawPayload,
    DateTimeOffset ReceivedAt);
