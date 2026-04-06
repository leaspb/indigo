namespace Indigo.Application.Abstractions;

public interface IExchangeSymbolMapper
{
    string SourceName { get; }

    bool TryMapToCanonical(string exchangeSymbol, out string canonicalTicker);
}
