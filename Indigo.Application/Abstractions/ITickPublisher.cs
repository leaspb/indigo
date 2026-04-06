using Indigo.Domain.Models;

namespace Indigo.Application.Abstractions;

public interface ITickPublisher
{
    Task PublishTickAsync(NormalizedTick tick, CancellationToken cancellationToken);

    Task PublishExchangeStatusAsync(ExchangeStatusChangedEvent statusChangedEvent, CancellationToken cancellationToken);
}
