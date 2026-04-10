using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class RecordingTickPublisher : ITickPublisher
{
    private readonly List<NormalizedTick> _publishedTicks = [];
    private readonly List<ExchangeStatusChangedEvent> _exchangeStatuses = [];

    public IReadOnlyCollection<NormalizedTick> PublishedTicks => _publishedTicks;

    public IReadOnlyCollection<ExchangeStatusChangedEvent> ExchangeStatuses => _exchangeStatuses;

    public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        _publishedTicks.Add(tick);
        return Task.CompletedTask;
    }

    public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
    {
        _exchangeStatuses.Add(statusChangedEvent);
        return Task.CompletedTask;
    }
}
