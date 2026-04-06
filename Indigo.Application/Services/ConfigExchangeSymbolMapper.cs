using Indigo.Application.Abstractions;

namespace Indigo.Application.Services;

public sealed class ConfigExchangeSymbolMapper : IExchangeSymbolMapper
{
    private readonly IReadOnlyDictionary<string, string> _symbolMappings;

    public ConfigExchangeSymbolMapper(string sourceName, IReadOnlyDictionary<string, string> symbolMappings)
    {
        SourceName = sourceName;
        _symbolMappings = symbolMappings;
    }

    public string SourceName { get; }

    public bool TryMapToCanonical(string exchangeSymbol, out string canonicalTicker)
        => _symbolMappings.TryGetValue(exchangeSymbol, out canonicalTicker!);
}
