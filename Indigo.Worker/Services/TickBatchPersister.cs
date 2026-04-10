using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace Indigo.Worker.Services;

internal sealed class TickBatchPersister
{
    private readonly ITickRepository _repository;
    private readonly PipelineOptions _options;
    private readonly ILogger _logger;
    private readonly ResiliencePipeline _retryPipeline;

    public TickBatchPersister(
        ITickRepository repository,
        PipelineOptions options,
        ILogger logger)
    {
        _repository = repository;
        _options = options;
        _logger = logger;

        var builder = new ResiliencePipelineBuilder();

        if (_options.BatchWriterRetryCount >= 1)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = _options.BatchWriterRetryCount,
                Delay = TimeSpan.FromMilliseconds(_options.BatchWriterRetryDelayMs),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    _logger.LogWarning(
                        args.Outcome.Exception,
                        "BulkInsertAsync attempt {Attempt} failed. Retrying...",
                        args.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                }
            });
        }

        _retryPipeline = builder.Build();
    }

    public async Task<bool> PersistAsync(IReadOnlyCollection<NormalizedTick> batch, CancellationToken cancellationToken)
    {
        try
        {
            await _retryPipeline.ExecuteAsync(async ct =>
            {
                await _repository.BulkInsertAsync(batch, ct);
            }, cancellationToken);

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "BulkInsertAsync failed after {RetryCount} retries. Dropping batch of {Count} ticks. Ingestion continues.",
                _options.BatchWriterRetryCount,
                batch.Count);
            return false;
        }
    }
}
