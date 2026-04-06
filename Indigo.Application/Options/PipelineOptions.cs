namespace Indigo.Application.Options;

public sealed class PipelineOptions
{
    public const string SectionName = "Pipeline";

    public int DedupWindowSize { get; init; } = 5_000;

    public int BatchSize { get; init; } = 500;

    public int FlushIntervalMs { get; init; } = 1_000;

    public int ChannelCapacity { get; init; } = 10_000;

    public int ChannelWarnThresholdPercent { get; init; } = 80;

    public int BatchWriterRetryCount { get; init; } = 3;

    public int ReconnectMaxDelaySeconds { get; init; } = 30;
}
