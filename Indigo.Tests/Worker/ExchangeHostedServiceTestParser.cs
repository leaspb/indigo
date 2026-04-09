using System.Globalization;
using System.Text.Json;
using Indigo.Domain.Models;

namespace Indigo.Tests.Worker;

internal static class ExchangeHostedServiceTestParser
{
    public static bool TryParse(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        using var document = JsonDocument.Parse(rawTick.RawPayload);
        var data = document.RootElement.GetProperty("data");
        parsedTick = new ParsedExchangeTick(
            data.GetProperty("s").GetString()!,
            decimal.Parse(data.GetProperty("p").GetString()!, CultureInfo.InvariantCulture),
            decimal.Parse(data.GetProperty("q").GetString()!, CultureInfo.InvariantCulture),
            DateTimeOffset.FromUnixTimeMilliseconds(data.GetProperty("T").GetInt64()));
        return true;
    }
}
