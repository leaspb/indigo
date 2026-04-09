using Indigo.Application.Abstractions;

namespace Indigo.Tests.Application;

internal sealed class StubExchangeSymbolMapper : IExchangeSymbolMapper
{
    private readonly string _rawSymbol;
    private readonly string _canonicalTicker;

    public StubExchangeSymbolMapper(string sourceName, string rawSymbol, string canonicalTicker)
    {
        SourceName = sourceName;
        _rawSymbol = rawSymbol;
        _canonicalTicker = canonicalTicker;
    }

    public string SourceName { get; }

    public bool TryMapToCanonical(string exchangeSymbol, out string canonicalTicker)
    {
        if (string.Equals(exchangeSymbol, _rawSymbol, StringComparison.OrdinalIgnoreCase))
        {
            canonicalTicker = _canonicalTicker;
            return true;
        }

        canonicalTicker = string.Empty;
        return false;
    }
}
