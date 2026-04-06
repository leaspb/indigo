namespace Indigo.Application.Options;

public sealed class ExchangeOptions
{
    public const string SectionName = "Exchanges";

    public string Name { get; init; } = string.Empty;

    public Dictionary<string, string> SymbolMappings { get; init; } = [];
}
