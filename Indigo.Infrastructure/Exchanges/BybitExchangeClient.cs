using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Infrastructure.Exchanges;

/// <summary>
/// Bybit exchange client with unified streaming + parsing.
/// </summary>
public sealed class BybitExchangeClient : BaseExchangeClient
{
    public BybitExchangeClient(
        ILogger<BybitExchangeClient> logger,
        IReadOnlyCollection<string> symbols,
        TimeSpan maxReconnectDelay)
        : base(logger, symbols, maxReconnectDelay)
    {
    }

    public override string Name => ExchangeNames.Bybit;

    protected override Uri BuildUri() =>
        new("wss://stream.bybit.com/v5/public/spot");

    protected override async Task OnConnectedAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var request = JsonSerializer.Serialize(new
        {
            op = "subscribe",
            args = Symbols.Select(symbol => $"publicTrade.{symbol}").ToArray()
        });

        var bytes = Encoding.UTF8.GetBytes(request);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    protected override IEnumerable<string> ExtractPayloads(string message)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;

        // Only process messages with a "topic" field (trade data)
        if (!root.TryGetProperty("topic", out _))
        {
            yield break;
        }

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in data.EnumerateArray())
        {
            yield return item.GetRawText();
        }
    }

    public override bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        try
        {
            using var document = JsonDocument.Parse(rawTick.RawPayload);
            var root = document.RootElement;

            var symbol = JsonParseHelpers.GetRequiredString(
                root, "s", "Trade payload does not contain a symbol (field 's').");

            // Bybit can use different timestamp fields: T, t, or ts
            var timestamp = root.TryGetProperty("T", out var tUpper) ? tUpper.GetInt64()
                : root.TryGetProperty("t", out var tLower) ? tLower.GetInt64()
                : root.TryGetProperty("ts", out var ts) ? ts.GetInt64()
                : throw new JsonException("Bybit payload missing timestamp field (T, t, or ts).");

            parsedTick = new ParsedExchangeTick(
                symbol,
                JsonParseHelpers.ParseDecimalSafe(root.GetProperty("p").GetString(), "price"),
                JsonParseHelpers.ParseDecimalSafe(root.GetProperty("v").GetString(), "volume"),
                DateTimeOffset.FromUnixTimeMilliseconds(timestamp));

            return true;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            parsedTick = default!;
            return false;
        }
    }
}
