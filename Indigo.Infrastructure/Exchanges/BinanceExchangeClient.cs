using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Infrastructure.Exchanges;

/// <summary>
/// Binance exchange client with unified streaming + parsing.
/// </summary>
public sealed class BinanceExchangeClient : BaseExchangeClient
{
    private const int SubscriptionRequestId = 1;

    public BinanceExchangeClient(
        ILogger<BinanceExchangeClient> logger,
        IReadOnlyCollection<string> symbols,
        TimeSpan maxReconnectDelay)
        : base(logger, symbols, maxReconnectDelay)
    {
    }

    public override string Name => ExchangeNames.Binance;

    protected override Uri BuildUri() =>
        new("wss://stream.binance.com:9443/ws");

    protected override async Task OnConnectedAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var request = JsonSerializer.Serialize(new
        {
            method = "SUBSCRIBE",
            @params = Symbols.Select(symbol => $"{symbol.ToLowerInvariant()}@trade").ToArray(),
            id = SubscriptionRequestId
        });

        var bytes = Encoding.UTF8.GetBytes(request);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    protected override IEnumerable<string> ExtractPayloads(string message)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;

        // Combined stream format: { "stream": "...", "data": { ... } }
        if (root.TryGetProperty("data", out var data))
        {
            yield return data.GetRawText();
            yield break;
        }

        // Fallback: treat entire message as payload
        yield return root.GetRawText();
    }

    public override bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        try
        {
            using var document = JsonDocument.Parse(rawTick.RawPayload);
            var root = document.RootElement;
            var data = root.TryGetProperty("data", out var dataElement) ? dataElement : root;

            var symbol = JsonParseHelpers.GetRequiredString(
                data, "s", "Trade payload does not contain a symbol (field 's').");

            parsedTick = new ParsedExchangeTick(
                symbol,
                JsonParseHelpers.ParseDecimalSafe(data.GetProperty("p").GetString(), "price"),
                JsonParseHelpers.ParseDecimalSafe(data.GetProperty("q").GetString(), "quantity"),
                DateTimeOffset.FromUnixTimeMilliseconds(data.GetProperty("T").GetInt64()));

            return true;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            parsedTick = default!;
            return false;
        }
    }
}
