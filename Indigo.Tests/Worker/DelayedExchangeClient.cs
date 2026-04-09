using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class DelayedExchangeClient : IExchangeClient
{
    private readonly IReadOnlyCollection<RawTick> _ticks;
    private readonly TimeSpan _delay;

    public DelayedExchangeClient(string name, IReadOnlyCollection<RawTick> ticks, TimeSpan delay)
    {
        Name = name;
        _ticks = ticks;
        _delay = delay;
    }

    public string Name { get; }

    public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var tick in _ticks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return tick;
            await Task.Delay(_delay, cancellationToken);
        }
    }

    public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        => ExchangeHostedServiceTestParser.TryParse(rawTick, out parsedTick);
}
