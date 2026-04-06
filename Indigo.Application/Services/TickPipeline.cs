using System.Threading.Channels;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Indigo.Application.Options;

namespace Indigo.Application.Services;

public sealed class TickPipeline
{
    private readonly NormalizationService _normalizationService;
    private readonly IReadOnlyDictionary<string, DedupWindow> _dedupWindows;
    private readonly Channel<NormalizedTick> _channel;
    private readonly PipelineOptions _options;
    private readonly ILogger<TickPipeline> _logger;

    public TickPipeline(
        NormalizationService normalizationService,
        IReadOnlyDictionary<string, DedupWindow> dedupWindows,
        Channel<NormalizedTick> channel,
        IOptions<PipelineOptions> options,
        ILogger<TickPipeline> logger)
    {
        _normalizationService = normalizationService;
        _dedupWindows = dedupWindows;
        _channel = channel;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<bool> ProcessAsync(RawTick rawTick, CancellationToken cancellationToken)
    {
        var normalizedTick = _normalizationService.Normalize(rawTick);
        if (normalizedTick is null)
        {
            _logger.LogWarning("Skipping raw tick from {Source} because normalization returned no result.", rawTick.Source);
            return false;
        }

        if (!_dedupWindows.TryGetValue(normalizedTick.Source, out var dedupWindow))
        {
            _logger.LogWarning("No dedup window registered for source {Source}.", normalizedTick.Source);
            return false;
        }

        if (dedupWindow.IsDuplicate(normalizedTick))
        {
            return false;
        }

        if (_channel.Reader.CanCount && _channel.Reader.Count >= WarningThreshold())
        {
            _logger.LogWarning(
                "Tick channel utilization crossed warning threshold: {Count}/{Capacity}.",
                _channel.Reader.Count,
                _options.ChannelCapacity);
        }

        await _channel.Writer.WriteAsync(normalizedTick, cancellationToken);
        return true;
    }

    private int WarningThreshold()
    {
        return (int)Math.Ceiling(_options.ChannelCapacity * (_options.ChannelWarnThresholdPercent / 100d));
    }
}
