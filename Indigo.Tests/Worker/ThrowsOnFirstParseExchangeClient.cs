using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal sealed class ThrowsOnFirstParseExchangeClient : IExchangeClient
{
    private readonly IReadOnlyList<RawTick> _ticks;
    private int _parseAttemptCount;

    public ThrowsOnFirstParseExchangeClient(string name, IReadOnlyList<RawTick> ticks)
    {
        Name = name;
        _ticks = ticks;
    }

    public string Name { get; }

    public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var tick in _ticks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return tick;
            await Task.Yield();
        }
    }

    public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        if (Interlocked.Increment(ref _parseAttemptCount) == 1)
        {
            throw new InvalidOperationException("synthetic parse failure");
        }

        return ExchangeHostedServiceTestParser.TryParse(rawTick, out parsedTick);
    }
}
