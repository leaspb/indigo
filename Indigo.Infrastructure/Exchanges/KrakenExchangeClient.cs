using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Infrastructure.Exchanges;

/// <summary>
/// Kraken exchange client with unified streaming + parsing.
/// </summary>
public sealed class KrakenExchangeClient : BaseExchangeClient
{
    public KrakenExchangeClient(
        ILogger<KrakenExchangeClient> logger,
        IReadOnlyCollection<string> symbols,
        TimeSpan maxReconnectDelay)
        : base(logger, symbols, maxReconnectDelay)
    {
    }

    public override string Name => ExchangeNames.Kraken;

    protected override Uri BuildUri(IReadOnlyCollection<string> symbols) => 
        new("wss://ws.kraken.com/v2");

    protected override async Task OnConnectedAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var request = JsonSerializer.Serialize(new
        {
            method = "subscribe",
            @params = new
            {
                channel = "trade",
                symbol = Symbols.ToArray(),
                snapshot = false
            }
        });

        var bytes = Encoding.UTF8.GetBytes(request);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    protected override bool ShouldSkipMessage(string message)
    {
        if (base.ShouldSkipMessage(message))
        {
            return true;
        }

        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;

        // Skip status messages
        if (root.TryGetProperty("channel", out var channel))
        {
            var channelName = channel.GetString();
            return string.Equals(channelName, "status", StringComparison.OrdinalIgnoreCase);
        }

        // Skip method messages (e.g., heartbeat, subscription status)
        return root.TryGetProperty("method", out _);
    }

    protected override IEnumerable<string> ExtractPayloads(string message)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;

        // Only process trade channel messages
        if (!root.TryGetProperty("channel", out var channel) ||
            !string.Equals(channel.GetString(), "trade", StringComparison.OrdinalIgnoreCase))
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
                root, "symbol", "Trade payload does not contain a symbol.");

            var price = root.GetProperty("price").GetDecimal();
            var qty = root.GetProperty("qty").GetDecimal();
            var timestamp = DateTimeOffset.Parse(
                JsonParseHelpers.GetRequiredString(root, "timestamp", "Trade payload does not contain a timestamp."),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal);

            parsedTick = new ParsedExchangeTick(symbol, price, qty, timestamp);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            parsedTick = default!;
            return false;
        }
    }
}
