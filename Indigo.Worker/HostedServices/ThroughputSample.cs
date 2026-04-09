namespace Indigo.Worker.HostedServices;

internal sealed record ThroughputSample(DateTimeOffset Timestamp, long ProcessedCount, double ElapsedSeconds);
