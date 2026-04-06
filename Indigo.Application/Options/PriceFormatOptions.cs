namespace Indigo.Application.Options;

public sealed class PriceFormatOptions
{
    public const string SectionName = "PriceFormats";

    public Dictionary<string, int> DecimalsByTicker { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
