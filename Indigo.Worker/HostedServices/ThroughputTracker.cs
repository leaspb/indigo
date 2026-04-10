using Microsoft.Extensions.Logging;

namespace Indigo.Worker.HostedServices;

/// <summary>
/// Tracks and logs throughput rates using a rolling window.
/// </summary>
internal sealed class ThroughputTracker
{
    private readonly TimeSpan _logInterval;
    private readonly TimeSpan _rollingWindow;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly object _lock = new();
    private readonly Queue<ThroughputSample> _samples = new();
    private long _totalCount;
    private long _lastLoggedCount;
    private DateTimeOffset _lastLoggedAt;

    public ThroughputTracker(
        TimeSpan logInterval,
        TimeSpan rollingWindow,
        TimeProvider? timeProvider,
        ILogger logger)
    {
        _logInterval = logInterval;
        _rollingWindow = rollingWindow;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
        _lastLoggedAt = _timeProvider.GetUtcNow();
    }

    public void RecordTick(long count)
    {
        Interlocked.Exchange(ref _totalCount, count);
    }

    public void TryLog()
    {
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            var elapsed = now - _lastLoggedAt;
            if (elapsed < _logInterval)
            {
                return;
            }

            var currentCount = Interlocked.Read(ref _totalCount);
            var processedSinceLastLog = currentCount - _lastLoggedCount;
            _samples.Enqueue(new ThroughputSample(now, processedSinceLastLog, elapsed.TotalSeconds));

            while (_samples.Count > 0 && now - _samples.Peek().Timestamp > _rollingWindow)
            {
                _samples.Dequeue();
            }

            var windowTicks = _samples.Sum(s => s.ProcessedCount);
            var windowSeconds = _samples.Sum(s => s.ElapsedSeconds);
            var rate = windowSeconds <= 0 ? 0 : windowTicks / windowSeconds;

            _logger.LogInformation(
                "Current throughput: {Rate:F2} ticks/sec (total {Count}).",
                rate,
                currentCount);

            _lastLoggedCount = currentCount;
            _lastLoggedAt = now;
        }
    }
}
