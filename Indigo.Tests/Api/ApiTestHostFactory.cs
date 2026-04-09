using Indigo.Api.HostedServices;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using StackExchange.Redis;

namespace Indigo.Tests.Api;

/// <summary>
/// A <see cref="WebApplicationFactory{TEntryPoint}"/> for the Indigo API that replaces
/// external-infrastructure dependencies (Redis, PostgreSQL, ISchemaManager, IConnectionMultiplexer)
/// with in-memory fakes so tests can boot and exercise HTTP endpoints without live services.
/// </summary>
public sealed class ApiTestHostFactory : WebApplicationFactory<Program>
{
    private IReadOnlyCollection<NormalizedTick> _seedTicks = Array.Empty<NormalizedTick>();

    /// <summary>
    /// Parameterless constructor required by xUnit IClassFixture.
    /// To seed the cache with specific ticks, call <see cref="WithSeedTicks"/> before creating a client.
    /// </summary>
    public ApiTestHostFactory() { }

    /// <summary>
    /// Sets the ticks that the fake <see cref="ITickCache"/> will return from GetAllLatestAsync.
    /// Must be called before the first <c>CreateClient()</c> call (i.e., before the host is built).
    /// </summary>
    public ApiTestHostFactory WithSeedTicks(IReadOnlyCollection<NormalizedTick> ticks)
    {
        _seedTicks = ticks;
        return this;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Provide minimal configuration to satisfy Options validation.
        builder.UseSetting("Database:ConnectionString", "Host=localhost;Database=test;Username=test;Password=test");
        builder.UseSetting("Database:RetentionDays", "7");
        builder.UseSetting("Redis:ConnectionString", "localhost:6379");
        builder.UseSetting("Api:CorsOrigins:0", "http://localhost:3000");
        builder.UseSetting("Exchanges:0:Name", "Binance");
        builder.UseSetting("Exchanges:0:SymbolMappings:BTCUSDT", "BTC-USDT");
        builder.UseSetting("Exchanges:0:SymbolMappings:ETHUSDT", "ETH-USDT");
        builder.UseSetting("Exchanges:1:Name", "Bybit");
        builder.UseSetting("Exchanges:1:SymbolMappings:BTCUSDT", "BTC-USDT");
        builder.UseSetting("Exchanges:2:Name", "Kraken");
        builder.UseSetting("Exchanges:2:SymbolMappings:XBT/USD", "BTC-USDT");

        builder.ConfigureServices(services =>
        {
            // Remove hosted services that reach live infrastructure at startup.
            services.RemoveAll<IHostedService>();

            // Remove infrastructure implementations that need live connections.
            services.RemoveAll<IConnectionMultiplexer>();
            services.RemoveAll<ISchemaManager>();
            services.RemoveAll<ITickCache>();
            services.RemoveAll<ITickRepository>();
            services.RemoveAll<ITickPublisher>();

            // Npgsql data source is resolved lazily so swap it out with a substitute.
            services.RemoveAll(typeof(Npgsql.NpgsqlDataSource));

            // Register test doubles.
            var fakeSchemaManager = Substitute.For<ISchemaManager>();
            fakeSchemaManager.ApplyMigrationAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            fakeSchemaManager.EnsurePartitionsExistAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            fakeSchemaManager.DropOldPartitionsAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            services.AddSingleton(fakeSchemaManager);

            var fakeCache = Substitute.For<ITickCache>();
            fakeCache.GetAllLatestAsync(Arg.Any<CancellationToken>())
                .Returns(_seedTicks);
            services.AddSingleton(fakeCache);

            services.AddSingleton(Substitute.For<ITickRepository>());
            services.AddSingleton(Substitute.For<ITickPublisher>());
            services.AddSingleton(Substitute.For<IConnectionMultiplexer>());

            // Suppress Options validation that would fail without a real connection string.
            services.PostConfigureAll<Microsoft.Extensions.Options.IOptions<object>>(_ => { });
        });
    }
}
