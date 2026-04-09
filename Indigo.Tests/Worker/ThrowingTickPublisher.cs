using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class ThrowingTickPublisher : ITickPublisher
{
    private readonly string _tickerToThrow;

    public ThrowingTickPublisher(string tickerToThrow)
    {
        _tickerToThrow = tickerToThrow;
    }

    public Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken)
    {
        if (tick.Ticker == _tickerToThrow)
        {
            throw new InvalidOperationException("publisher unavailable");
        }

        return Task.CompletedTask;
    }

    public Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken)
        => Task.CompletedTask;
}
