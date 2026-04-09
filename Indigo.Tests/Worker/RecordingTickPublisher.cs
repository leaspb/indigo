using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class RecordingTickPublisher : ITickPublisher
{
    public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
        => Task.CompletedTask;
}
