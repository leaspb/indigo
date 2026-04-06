using Indigo.Application.Services;
using Indigo.Domain.Models;

namespace Indigo.Tests.Application;

public sealed class DedupWindowTests
{
    [Fact]
    public void IsDuplicate_ReturnsTrue_ForMatchingTick()
    {
        var tick = CreateTick();
        var window = new DedupWindow(10);

        var firstSeen = window.IsDuplicate(tick);
        var secondSeen = window.IsDuplicate(tick);

        Assert.False(firstSeen);
        Assert.True(secondSeen);
    }

    [Fact]
    public void IsDuplicate_ReturnsFalse_WhenOldestItemWasEvicted()
    {
        var tick1 = CreateTick(ticker: "BTC-USDT");
        var tick2 = CreateTick(ticker: "ETH-USDT");
        var tick3 = CreateTick(ticker: "SOL-USDT");
        var window = new DedupWindow(2);

        _ = window.IsDuplicate(tick1);
        _ = window.IsDuplicate(tick2);
        _ = window.IsDuplicate(tick3);

        var seenAgain = window.IsDuplicate(tick1);

        Assert.False(seenAgain);
    }

    private static NormalizedTick CreateTick(
        string source = "Binance",
        string ticker = "BTC-USDT",
        decimal price = 100m,
        decimal volume = 1m,
        long exchangeTimestampMs = 1710000000000)
    {
        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(exchangeTimestampMs);
        return new NormalizedTick(source, ticker, price, volume, timestamp, timestamp, "{}");
    }
}
