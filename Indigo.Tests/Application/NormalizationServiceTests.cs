using Indigo.Application.Abstractions;
using Indigo.Application.Services;
using Indigo.Domain.Constants;
using Indigo.Domain.Models;
using Indigo.Infrastructure.Exchanges;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using System.Linq;

namespace Indigo.Tests.Application;

public sealed class NormalizationServiceTests
{
    private readonly NormalizationService _service;

    public NormalizationServiceTests()
    {
        // Use real exchange clients with test symbol lists
        var binanceClient = CreateBinanceClient();
        var bybitClient = CreateBybitClient();
        var krakenClient = CreateKrakenClient();

        var symbolMappers = new IExchangeSymbolMapper[]
        {
            new ConfigExchangeSymbolMapper(ExchangeNames.Binance, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["BTCUSDT"] = "BTC-USDT",
                ["ETHUSDT"] = "ETH-USDT",
                ["SOLUSDT"] = "SOL-USDT",
                ["DOGEUSDT"] = "DOGE-USDT",
                ["TONUSDT"] = "TON-USDT"
            }),
            new ConfigExchangeSymbolMapper(ExchangeNames.Bybit, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["BTCUSDT"] = "BTC-USDT",
                ["ETHUSDT"] = "ETH-USDT",
                ["SOLUSDT"] = "SOL-USDT",
                ["DOGEUSDT"] = "DOGE-USDT",
                ["TONUSDT"] = "TON-USDT"
            }),
            new ConfigExchangeSymbolMapper(ExchangeNames.Kraken, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["XBT/USD"] = "BTC-USDT",
                ["ETH/USD"] = "ETH-USDT",
                ["SOL/USD"] = "SOL-USDT",
                ["DOGE/USD"] = "DOGE-USDT",
                ["TON/USD"] = "TON-USDT"
            })
        };

        _service = new NormalizationService(
            new IExchangeClient[] { binanceClient, bybitClient, krakenClient },
            symbolMappers,
            NullLogger<NormalizationService>.Instance);
    }

    private static BinanceExchangeClient CreateBinanceClient() =>
        new(NullLogger<BinanceExchangeClient>.Instance, Array.Empty<string>(), TimeSpan.FromSeconds(30));

    private static BybitExchangeClient CreateBybitClient() =>
        new(NullLogger<BybitExchangeClient>.Instance, Array.Empty<string>(), TimeSpan.FromSeconds(30));

    private static KrakenExchangeClient CreateKrakenClient() =>
        new(NullLogger<KrakenExchangeClient>.Instance, Array.Empty<string>(), TimeSpan.FromSeconds(30));

    [Fact]
    public void Normalize_ParsesBinanceCombinedStreamPayload()
    {
        var rawTick = new RawTick(
            "Binance",
            """
            {
              "stream": "btcusdt@trade",
              "data": {
                "s": "BTCUSDT",
                "p": "64000.50",
                "q": "0.250",
                "T": 1710000000123
              }
            }
            """,
            DateTimeOffset.FromUnixTimeMilliseconds(1710000000999));

        var result = _service.Normalize(rawTick);

        Assert.NotNull(result);
        Assert.Equal("BTC-USDT", result!.Ticker);
        Assert.Equal(64000.50m, result.Price);
        Assert.Equal(0.250m, result.Volume);
    }

    [Fact]
    public void Normalize_ParsesBybitPayload()
    {
        var rawTick = new RawTick(
            "Bybit",
            """
            {
              "s": "BTCUSDT",
              "p": "64123.45",
              "v": "0.100",
              "T": 1710000000456
            }
            """,
            DateTimeOffset.FromUnixTimeMilliseconds(1710000000999));

        var result = _service.Normalize(rawTick);

        Assert.NotNull(result);
        Assert.Equal("BTC-USDT", result!.Ticker);
        Assert.Equal(64123.45m, result.Price);
        Assert.Equal(0.100m, result.Volume);
    }

    [Fact]
    public void Normalize_ParsesKrakenTradePayload()
    {
        var rawTick = new RawTick(
            "Kraken",
            """
            {
              "symbol": "XBT/USD",
              "price": 64001.1,
              "qty": 0.42,
              "timestamp": "2024-03-09T22:13:20.123000Z"
            }
            """,
            DateTimeOffset.FromUnixTimeMilliseconds(1710000000999));

        var result = _service.Normalize(rawTick);

        Assert.NotNull(result);
        Assert.Equal("BTC-USDT", result!.Ticker);
        Assert.Equal(64001.1m, result.Price);
        Assert.Equal(0.42m, result.Volume);
    }

    [Fact]
    public void Normalize_ReturnsNull_ForUnknownSymbol()
    {
        var rawTick = new RawTick(
            "Binance",
            """
            {
              "data": {
                "s": "UNKNOWN",
                "p": "1.0",
                "q": "1.0",
                "T": 1710000000123
              }
            }
            """,
            DateTimeOffset.UtcNow);

        var result = _service.Normalize(rawTick);

        Assert.Null(result);
    }

    [Fact]
    public void Normalize_ReturnsNull_ForMalformedPayload()
    {
        var rawTick = new RawTick("Binance", "{ not-json", DateTimeOffset.UtcNow);

        var result = _service.Normalize(rawTick);

        Assert.Null(result);
    }

    [Fact]
    public void Normalize_UsesRegisteredParserAndMapperStrategy()
    {
        var exchange = new TestExchangeClient("Custom", ParseCustom);
        var mapper = new StubExchangeSymbolMapper("Custom", "RAW-PAIR", "TEST-PAIR");
        var service = new NormalizationService([exchange], [mapper], NullLogger<NormalizationService>.Instance);
        var rawTick = new RawTick("Custom", "{}", DateTimeOffset.UnixEpoch);

        var result = service.Normalize(rawTick);

        Assert.NotNull(result);
        Assert.Equal("TEST-PAIR", result!.Ticker);

        static bool ParseCustom(RawTick rawTick, out ParsedExchangeTick parsed)
        {
            parsed = new ParsedExchangeTick("RAW-PAIR", 1m, 2m, rawTick.ReceivedAt);
            return true;
        }
    }

    /// <summary>
    /// Test exchange client implementation for unit tests.
    /// </summary>
    private sealed class TestExchangeClient : IExchangeClient
    {
        private readonly ParseFunc _parseFunc;

        public delegate bool ParseFunc(RawTick rawTick, out ParsedExchangeTick parsedTick);

        public TestExchangeClient(string name, ParseFunc parseFunc)
        {
            Name = name;
            _parseFunc = parseFunc;
        }

        public string Name { get; }

        public IAsyncEnumerable<RawTick> StreamAsync(CancellationToken cancellationToken)
        {
            return StreamImpl();
            
#pragma warning disable CS1998
            static async IAsyncEnumerable<RawTick> StreamImpl()
            {
                yield break;
            }
#pragma warning restore CS1998
        }

        public bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
        {
            return _parseFunc(rawTick, out parsedTick);
        }
    }

    private sealed class StubExchangeSymbolMapper : IExchangeSymbolMapper
    {
        private readonly string _rawSymbol;
        private readonly string _canonicalTicker;

        public StubExchangeSymbolMapper(string sourceName, string rawSymbol, string canonicalTicker)
        {
            SourceName = sourceName;
            _rawSymbol = rawSymbol;
            _canonicalTicker = canonicalTicker;
        }

        public string SourceName { get; }

        public bool TryMapToCanonical(string exchangeSymbol, out string canonicalTicker)
        {
            if (string.Equals(exchangeSymbol, _rawSymbol, StringComparison.OrdinalIgnoreCase))
            {
                canonicalTicker = _canonicalTicker;
                return true;
            }

            canonicalTicker = string.Empty;
            return false;
        }
    }
}
