using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class ThrowingStatusPublisher : ITickPublisher
{
    private readonly bool _failInitialStatus;
    private readonly bool _failFinalStatus;
    private int _statusPublishCount;

    public ThrowingStatusPublisher(bool failInitialStatus, bool failFinalStatus)
    {
        _failInitialStatus = failInitialStatus;
        _failFinalStatus = failFinalStatus;
    }

    public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
    {
        _statusPublishCount++;

        if (_statusPublishCount == 1 && _failInitialStatus)
        {
            throw new InvalidOperationException("initial status publish failed");
        }

        if (_statusPublishCount > 1 && _failFinalStatus)
        {
            throw new InvalidOperationException("final status publish failed");
        }

        return Task.CompletedTask;
    }
}
