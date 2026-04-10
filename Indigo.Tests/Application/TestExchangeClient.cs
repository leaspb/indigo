using Indigo.Application.Abstractions;
using Indigo.Domain.Models;

namespace Indigo.Tests.Application;

internal sealed class TestExchangeClient : IExchangeClient
{
    private readonly Func<RawTick, (bool Success, ParsedExchangeTick ParsedTick)> _parseFunc;

    public TestExchangeClient(
        string name,
        Func<RawTick, (bool Success, ParsedExchangeTick ParsedTick)> parseFunc)
    {
        Name = name;
        _parseFunc = parseFunc;
    }

    public string Name { get; }

    public event Action<ExchangeStatusChangedEvent>? StatusChanged
    {
        add { }
        remove { }
    }

    public async IAsyncEnumerable<RawTick> StreamAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();
        yield break;
    }

    public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        var result = _parseFunc(rawTick);
        parsedTick = result.ParsedTick;
        return result.Success;
    }
}
