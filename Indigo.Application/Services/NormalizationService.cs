using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Application.Services;

public sealed class NormalizationService
{
    private readonly IReadOnlyDictionary<string, IExchangeClient> _exchanges;
    private readonly IReadOnlyDictionary<string, IExchangeSymbolMapper> _symbolMappers;
    private readonly ILogger<NormalizationService> _logger;

    public NormalizationService(
        IEnumerable<IExchangeClient> exchanges,
        IEnumerable<IExchangeSymbolMapper> symbolMappers,
        ILogger<NormalizationService> logger)
    {
        _exchanges = exchanges.ToDictionary(exchange => exchange.Name, StringComparer.OrdinalIgnoreCase);
        _symbolMappers = symbolMappers.ToDictionary(mapper => mapper.SourceName, StringComparer.OrdinalIgnoreCase);
        _logger = logger;
    }

    public NormalizedTick? Normalize(RawTick rawTick)
    {
        ArgumentNullException.ThrowIfNull(rawTick);

        if (!_exchanges.TryGetValue(rawTick.Source, out var exchange))
        {
            _logger.LogWarning("Unsupported source {Source} encountered during normalization.", rawTick.Source);
            return null;
        }

        if (!_symbolMappers.TryGetValue(rawTick.Source, out var symbolMapper))
        {
            _logger.LogWarning("No symbol mapper registered for source {Source}.", rawTick.Source);
            return null;
        }

        if (!exchange.TryParseRawTick(rawTick, out var parsedTick))
        {
            _logger.LogWarning("Failed to parse raw tick from {Source}.", rawTick.Source);
            return null;
        }

        if (!symbolMapper.TryMapToCanonical(parsedTick.SourceSymbol, out var ticker))
        {
            _logger.LogWarning("Unknown symbol {Symbol} for source {Source}.", parsedTick.SourceSymbol, rawTick.Source);
            return null;
        }

        return new NormalizedTick(
            rawTick.Source,
            ticker,
            parsedTick.Price,
            parsedTick.Volume,
            parsedTick.ExchangeTimestamp,
            rawTick.ReceivedAt,
            rawTick.RawPayload);
    }
}
