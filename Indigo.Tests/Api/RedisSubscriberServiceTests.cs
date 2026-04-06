using System.Text.Json;
using Indigo.Api.HostedServices;
using Indigo.Api.Hubs;
using Indigo.Domain.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using StackExchange.Redis;

namespace Indigo.Tests.Api;

/// <summary>
/// Unit tests for <see cref="RedisSubscriberService"/> covering tick forwarding,
/// exchange-status forwarding, and malformed-payload tolerance without a live Redis server.
/// </summary>
public sealed class RedisSubscriberServiceTests
{
    // ---------------------------------------------------------------------------
    // Infrastructure helpers
    // ---------------------------------------------------------------------------

    private sealed class ServiceContext
    {
        public RedisSubscriberService Service { get; init; } = null!;
        public ISubscriber Subscriber { get; init; } = null!;
        public IClientProxy AllProxy { get; init; } = null!;
        public ILogger<RedisSubscriberService> Logger { get; init; } = null!;
    }

    private static ServiceContext BuildService()
    {
        var subscriber = Substitute.For<ISubscriber>();
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetSubscriber(Arg.Any<object?>()).Returns(subscriber);

        // IHubContext<TickHub>.Clients is IHubClients (non-generic).
        var allProxy = Substitute.For<IClientProxy>();
        var hubClients = Substitute.For<IHubClients>();
        hubClients.All.Returns(allProxy);

        var hubContext = Substitute.For<IHubContext<TickHub>>();
        hubContext.Clients.Returns(hubClients);

        var logger = Substitute.For<ILogger<RedisSubscriberService>>();

        var service = new RedisSubscriberService(redis, hubContext, logger);
        return new ServiceContext
        {
            Service = service,
            Subscriber = subscriber,
            AllProxy = allProxy,
            Logger = logger,
        };
    }

    /// <summary>
    /// Starts the service, captures the callback for the specified Redis channel,
    /// then cancels to stop the service.
    /// </summary>
    private static async Task<Action<RedisChannel, RedisValue>> StartAndCaptureHandlerAsync(
        RedisSubscriberService service,
        ISubscriber subscriber,
        string channelName)
    {
        Action<RedisChannel, RedisValue>? captured = null;

        subscriber
            .When(s => s.SubscribeAsync(
                Arg.Is<RedisChannel>(c => c == RedisChannel.Literal(channelName)),
                Arg.Any<Action<RedisChannel, RedisValue>>(),
                Arg.Any<CommandFlags>()))
            .Do(ci => captured = ci.ArgAt<Action<RedisChannel, RedisValue>>(1));

        using var cts = new CancellationTokenSource();
        var running = service.StartAsync(cts.Token);
        await cts.CancelAsync();

        try { await running; } catch (OperationCanceledException) { }

        Assert.NotNull(captured);
        return captured!;
    }

    // ---------------------------------------------------------------------------
    // Tick forwarding
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_TickPayload_ForwardsToSignalROnTick()
    {
        var ctx = BuildService();
        var handler = await StartAndCaptureHandlerAsync(ctx.Service, ctx.Subscriber, "ticks");

        var tick = new NormalizedTick(
            "binance", "BTC/USD", 62000m, 1.5m,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{}");

        var json = JsonSerializer.Serialize(tick);
        handler(RedisChannel.Literal("ticks"), json);

        // Give the async lambda a moment to execute.
        await Task.Delay(100);

        // IClientProxy.SendAsync is an extension method that calls SendCoreAsync.
        await ctx.AllProxy.Received(1).SendCoreAsync(
            TickHub.OnTick,
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // Exchange-status forwarding
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_ExchangeStatusPayload_ForwardsToSignalROnExchangeStatus()
    {
        var ctx = BuildService();
        var handler = await StartAndCaptureHandlerAsync(ctx.Service, ctx.Subscriber, "exchange-status");

        var status = new ExchangeStatusChangedEvent("binance", true, DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize(status);
        handler(RedisChannel.Literal("exchange-status"), json);

        await Task.Delay(100);

        await ctx.AllProxy.Received(1).SendCoreAsync(
            TickHub.OnExchangeStatus,
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------------------
    // Malformed payload tolerance
    // ---------------------------------------------------------------------------

    [Fact]
    public async Task ExecuteAsync_MalformedTickPayload_LogsWarningAndDoesNotThrow()
    {
        var ctx = BuildService();
        var handler = await StartAndCaptureHandlerAsync(ctx.Service, ctx.Subscriber, "ticks");

        // Act: invoke handler with invalid JSON — must not escape the handler.
        Exception? thrown = null;
        try
        {
            handler(RedisChannel.Literal("ticks"), "not-valid-json");
            await Task.Delay(100);
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.Null(thrown);

        // No tick forwarded.
        await ctx.AllProxy.DidNotReceive().SendCoreAsync(
            TickHub.OnTick,
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());

        // Warning was logged (ILogger.Log<TState> is the underlying virtual method).
        ctx.Logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object?>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object?, Exception?, string>>());
    }

    [Fact]
    public async Task ExecuteAsync_MalformedExchangeStatusPayload_LogsWarningAndDoesNotThrow()
    {
        var ctx = BuildService();
        var handler = await StartAndCaptureHandlerAsync(ctx.Service, ctx.Subscriber, "exchange-status");

        Exception? thrown = null;
        try
        {
            handler(RedisChannel.Literal("exchange-status"), "{invalid");
            await Task.Delay(100);
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.Null(thrown);

        await ctx.AllProxy.DidNotReceive().SendCoreAsync(
            TickHub.OnExchangeStatus,
            Arg.Any<object[]>(),
            Arg.Any<CancellationToken>());

        ctx.Logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object?>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object?, Exception?, string>>());
    }
}
