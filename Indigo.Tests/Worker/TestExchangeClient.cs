using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class TestExchangeClient : IExchangeClient
{
    private readonly IReadOnlyCollection<RawTick> _ticks;

    public TestExchangeClient(string name, IReadOnlyCollection<RawTick> ticks)
    {
        Name = name;
        _ticks = ticks;
    }

    public string Name { get; }

    public event Action<ExchangeStatusChangedEvent>? StatusChanged;

    public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        StatusChanged?.Invoke(new ExchangeStatusChangedEvent(Name, true, DateTimeOffset.UtcNow));

        try
        {
            foreach (var tick in _ticks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return tick;
                await Task.Yield();
            }
        }
        finally
        {
            StatusChanged?.Invoke(new ExchangeStatusChangedEvent(Name, false, DateTimeOffset.UtcNow));
        }
    }

    public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        => ExchangeHostedServiceTestParser.TryParse(rawTick, out parsedTick);
}
