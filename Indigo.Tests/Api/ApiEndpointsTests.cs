using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Indigo.Domain.Models;

namespace Indigo.Tests.Api;

/// <summary>
/// Integration-style tests for the Phase 03 REST API surface.
/// Each test boots the API via <see cref="ApiTestHostFactory"/> without live Redis or PostgreSQL.
/// </summary>
public sealed class ApiEndpointsTests : IClassFixture<ApiTestHostFactory>, IDisposable
{
    private readonly ApiTestHostFactory _defaultFactory;
    private readonly HttpClient _client;

    public ApiEndpointsTests(ApiTestHostFactory factory)
    {
        _defaultFactory = factory;
        _client = factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    [Fact]
    public async Task GetHealth_Returns200WithHealthyStatus()
    {
        var response = await _client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetQuotesLatest_Returns200AndTicksSortedByTickerThenSource()
    {
        // Arrange: seed three ticks out of order.
        var seedTicks = new[]
        {
            new NormalizedTick("Kraken",  "BTC-USDT", 62000m, 1.5m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
            new NormalizedTick("Binance", "ETH-USDT", 3200m,  0.8m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
            new NormalizedTick("Bybit",   "BTC-USDT", 61990m, 2.1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
        };

        // Use a fresh factory with seed ticks (separate from the class fixture to avoid shared state).
        await using var seededFactory = new ApiTestHostFactory().WithSeedTicks(seedTicks);
        using var client = seededFactory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes/latest");

        // Assert: HTTP 200
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ticks = await response.Content.ReadFromJsonAsync<JsonElement[]>();
        Assert.NotNull(ticks);
        Assert.Equal(3, ticks!.Length);

        // Expected sort order: Ticker ASC, then Source ASC
        // BTC-USDT + Bybit, BTC-USDT + Kraken, ETH-USDT + Binance
        Assert.Equal("BTC-USDT", ticks[0].GetProperty("ticker").GetString());
        Assert.Equal("Bybit",    ticks[0].GetProperty("source").GetString());

        Assert.Equal("BTC-USDT", ticks[1].GetProperty("ticker").GetString());
        Assert.Equal("Kraken",   ticks[1].GetProperty("source").GetString());

        Assert.Equal("ETH-USDT", ticks[2].GetProperty("ticker").GetString());
        Assert.Equal("Binance",  ticks[2].GetProperty("source").GetString());
    }

    [Fact]
    public async Task GetQuotesLatest_FiltersOutTicksThatAreNotConfiguredInCurrentExchangeOptions()
    {
        var seedTicks = new[]
        {
            new NormalizedTick("Binance", "BTC-USDT", 62000m, 1.5m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
            new NormalizedTick("Binance", "ADA-USDT", 0.55m,  500m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
            new NormalizedTick("Unknown",  "BTC-USDT", 61990m, 2.1m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}"),
        };

        await using var seededFactory = new ApiTestHostFactory().WithSeedTicks(seedTicks);
        using var client = seededFactory.CreateClient();

        var response = await client.GetAsync("/api/quotes/latest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ticks = await response.Content.ReadFromJsonAsync<JsonElement[]>();
        Assert.NotNull(ticks);
        Assert.Single(ticks!);
        Assert.Equal("Binance", ticks[0].GetProperty("source").GetString());
        Assert.Equal("BTC-USDT", ticks[0].GetProperty("ticker").GetString());
    }

    [Fact]
    public async Task GetSwagger_ReturnsSuccess()
    {
        var response = await _client.GetAsync("/swagger");

        Assert.True(
            response.StatusCode == HttpStatusCode.OK ||
            response.StatusCode == HttpStatusCode.Redirect ||
            response.StatusCode == HttpStatusCode.MovedPermanently,
            $"Expected Swagger to be accessible but got {response.StatusCode}");
    }

    [Fact]
    public async Task GetSwaggerDocument_ReturnsSuccess()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
