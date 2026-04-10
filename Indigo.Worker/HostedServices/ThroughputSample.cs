namespace Indigo.Worker.HostedServices;

internal readonly record struct ThroughputSample(
    DateTimeOffset Timestamp,
    long ProcessedCount,
    double ElapsedSeconds);
