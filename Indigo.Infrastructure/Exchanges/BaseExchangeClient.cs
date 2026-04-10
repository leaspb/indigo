using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Indigo.Application.Abstractions;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;

namespace Indigo.Infrastructure.Exchanges;

/// <summary>
/// Base class for exchange client implementations. Provides WebSocket connection management,
/// reconnection logic, and message streaming. Subclasses implement exchange-specific
/// behavior through template methods.
/// </summary>
public abstract class BaseExchangeClient : IExchangeClient
{
    private const int WebSocketBufferSize = 16 * 1024;
    private const int WebSocketKeepAliveSeconds = 20;
    private const int InitialReconnectDelaySeconds = 1;
    private const int BackoffMultiplier = 2;

    private readonly ILogger _logger;
    private readonly IReadOnlyCollection<string> _symbols;
    private readonly TimeSpan _maxReconnectDelay;
    private int _connectionState;

    protected BaseExchangeClient(
        ILogger logger,
        IReadOnlyCollection<string> symbols,
        TimeSpan maxReconnectDelay)
    {
        _logger = logger;
        _symbols = symbols;
        _maxReconnectDelay = maxReconnectDelay;
    }

    /// <summary>
    /// Exchange name — single source of truth for the source identifier.
    /// </summary>
    public abstract string Name { get; }

    public event Action<ExchangeStatusChangedEvent>? StatusChanged;

    /// <summary>
    /// WebSocket base URI for this exchange.
    /// </summary>
    protected abstract Uri BuildUri();

    /// <summary>
    /// Called after successful WebSocket connection. Use for sending subscription messages.
    /// </summary>
    protected virtual Task OnConnectedAsync(ClientWebSocket socket, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Extracts individual tick payloads from a raw WebSocket message.
    /// Some exchanges wrap multiple ticks in a single message.
    /// </summary>
    protected abstract IEnumerable<string> ExtractPayloads(string message);

    /// <summary>
    /// Filter out messages that are not tick data (e.g., status updates, heartbeats).
    /// </summary>
    protected virtual bool ShouldSkipMessage(string message) => string.IsNullOrWhiteSpace(message);

    /// <summary>
    /// Parse a raw tick payload into a structured tick.
    /// Returns false if parsing fails (invalid JSON, missing fields, etc.).
    /// </summary>
    public abstract bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick);

    /// <summary>
    /// Access to configured symbols for this exchange.
    /// </summary>
    protected IReadOnlyCollection<string> Symbols => _symbols;

    public async IAsyncEnumerable<RawTick> StreamAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<RawTick>();
        var runLoopTask = Task.Run(() => RunLoopAsync(channel.Writer, cancellationToken), cancellationToken);

        try
        {
            await foreach (var tick in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return tick;
            }
        }
        finally
        {
            // Ensure any exception from the run loop is observed to prevent unobserved task exceptions.
            if (runLoopTask.IsFaulted)
            {
                _logger.LogWarning(runLoopTask.Exception, "{Exchange} stream loop faulted.", Name);
            }
        }
    }

    private async Task RunLoopAsync(ChannelWriter<RawTick> writer, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromSeconds(InitialReconnectDelaySeconds);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(WebSocketKeepAliveSeconds);

                try
                {
                    var uri = BuildUri();
                    _logger.LogInformation("Connecting to {Exchange} websocket at {Uri}", Name, uri);
                    await socket.ConnectAsync(uri, cancellationToken);
                    await OnConnectedAsync(socket, cancellationToken);
                    PublishStatusChanged(isConnected: true);

                    _logger.LogInformation("{Exchange} websocket connected.", Name);
                    delay = TimeSpan.FromSeconds(InitialReconnectDelaySeconds);

                    await foreach (var rawMessage in ReceiveMessagesAsync(socket, cancellationToken))
                    {
                        if (ShouldSkipMessage(rawMessage))
                        {
                            continue;
                        }

                        foreach (var payload in ExtractPayloads(rawMessage))
                        {
                            await writer.WriteAsync(new RawTick(Name, payload, DateTimeOffset.UtcNow), cancellationToken);
                        }
                    }

                    PublishStatusChanged(isConnected: false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    PublishStatusChanged(isConnected: false);
                    _logger.LogWarning(exception, "{Exchange} websocket failed. Reconnecting in {Delay}.", Name, delay);
                    await Task.Delay(delay, cancellationToken);
                    delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * BackoffMultiplier, _maxReconnectDelay.TotalSeconds));
                }
            }
        }
        finally
        {
            PublishStatusChanged(isConnected: false);
            writer.TryComplete();
        }
    }

    private void PublishStatusChanged(bool isConnected)
    {
        var nextState = isConnected ? 1 : 0;
        var previousState = Interlocked.Exchange(ref _connectionState, nextState);
        if (previousState == nextState)
        {
            return;
        }

        StatusChanged?.Invoke(new ExchangeStatusChangedEvent(Name, isConnected, DateTimeOffset.UtcNow));
    }

    private static async IAsyncEnumerable<string> ReceiveMessagesAsync(
        ClientWebSocket socket,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[WebSocketBufferSize];

        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            using var stream = new MemoryStream();
            WebSocketReceiveResult result;

            do
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", cancellationToken);
                    yield break;
                }

                stream.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Text)
            {
                yield return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}
