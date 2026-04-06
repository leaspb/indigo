using System.Collections.Generic;
using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Indigo.Infrastructure.Exchanges;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Indigo.Tests.Application;

public sealed class TickPipelineTests
{
    [Fact]
    public async Task ProcessAsync_WritesNormalizedNonDuplicateTickToChannel()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var pipeline = CreatePipeline(channel);
        var rawTick = new RawTick(
            "Binance",
            """
            {
              "data": {
                "s": "BTCUSDT",
                "p": "64000.50",
                "q": "0.250",
                "T": 1710000000123
              }
            }
            """,
            DateTimeOffset.FromUnixTimeMilliseconds(1710000000999));

        var accepted = await pipeline.ProcessAsync(rawTick, CancellationToken.None);
        var dequeued = await channel.Reader.ReadAsync(CancellationToken.None);

        Assert.True(accepted);
        Assert.Equal("BTC-USDT", dequeued.Ticker);
    }

    [Fact]
    public async Task ProcessAsync_DropsDuplicateTick()
    {
        var channel = Channel.CreateBounded<NormalizedTick>(8);
        var pipeline = CreatePipeline(channel);
        var rawTick = new RawTick(
            "Binance",
            """
            {
              "data": {
                "s": "BTCUSDT",
                "p": "64000.50",
                "q": "0.250",
                "T": 1710000000123
              }
            }
            """,
            DateTimeOffset.FromUnixTimeMilliseconds(1710000000999));

        var firstAccepted = await pipeline.ProcessAsync(rawTick, CancellationToken.None);
        _ = await channel.Reader.ReadAsync(CancellationToken.None);
        var secondAccepted = await pipeline.ProcessAsync(rawTick, CancellationToken.None);

        Assert.True(firstAccepted);
        Assert.False(secondAccepted);
        Assert.False(channel.Reader.TryRead(out _));
    }

    private static TickPipeline CreatePipeline(Channel<NormalizedTick> channel)
    {
        var options = Options.Create(new PipelineOptions
        {
            ChannelCapacity = 8,
            ChannelWarnThresholdPercent = 80,
            DedupWindowSize = 8
        });

        var dedupWindows = new Dictionary<string, DedupWindow>(StringComparer.OrdinalIgnoreCase)
        {
            ["Binance"] = new(8),
            ["Bybit"] = new(8),
            ["Kraken"] = new(8)
        };

        // Create real exchange clients for the pipeline test
        var testExchanges = new IExchangeClient[]
        {
            new BinanceExchangeClient(NullLogger<BinanceExchangeClient>.Instance, new[] { "BTCUSDT" }, TimeSpan.FromSeconds(30)),
            new BybitExchangeClient(NullLogger<BybitExchangeClient>.Instance, new[] { "BTCUSDT" }, TimeSpan.FromSeconds(30)),
            new KrakenExchangeClient(NullLogger<KrakenExchangeClient>.Instance, new[] { "XBT/USD" }, TimeSpan.FromSeconds(30))
        };

        return new TickPipeline(
            new NormalizationService(
                testExchanges,
                [
                    new ConfigExchangeSymbolMapper("Binance", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["BTCUSDT"] = "BTC-USDT"
                    }),
                    new ConfigExchangeSymbolMapper("Bybit", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["BTCUSDT"] = "BTC-USDT"
                    }),
                    new ConfigExchangeSymbolMapper("Kraken", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["XBT/USD"] = "BTC-USDT"
                    })
                ],
                NullLogger<NormalizationService>.Instance),
            dedupWindows,
            channel,
            options,
            NullLogger<TickPipeline>.Instance);
    }
}
