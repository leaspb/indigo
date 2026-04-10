A self-hosted real-time market data aggregation system. It ingests ticks from multiple exchange feeds, normalizes and deduplicates them, stores them through the backend pipeline, and exposes the current market view through an API plus a live browser UI.

## Architecture

```text
Binance feed ─┐
Bybit feed   ─┼─► Normalize ─► Dedup ─► Channel ─► BatchWriter ─► Storage
Kraken feed  ─┘                                      │
                                                     └─► Publisher ──► SignalR ──► Browser
```

## Prerequisites

Docker Desktop is the intended runtime.

For local non-Docker development in this workspace, the code also currently builds with:
- .NET SDK 9.x for `net8.0` projects
- Node.js 25.x and npm 11.x

## Quickstart

```bash
docker compose up --build
```

## Service URLs

- UI: `http://localhost:3080`
- API: `http://localhost:5080`
- Swagger: `http://localhost:5080/swagger/index.html`
- Health: `http://localhost:5080/api/health`

## Logs

- Live container logs: `docker compose logs -f indigo-worker`
- Live API logs: `docker compose logs -f indigo-api`
- Host-mounted logs directory: `./logs/`

## Stop

```bash
docker compose down
```

Remove volumes too:

```bash
docker compose down -v
```

## Local Development

Worker and API both include `appsettings.Local.json.example`.

Typical local setup:

```bash
cp Indigo.Worker/appsettings.Local.json.example Indigo.Worker/appsettings.Local.json
cp Indigo.Api/appsettings.Local.json.example Indigo.Api/appsettings.Local.json
```

Frontend local dev:

```bash
cd indigo.Web
npm install
npm run dev
```

Backend local verification:

```bash
dotnet build Indigo.sln
dotnet test Indigo.Tests/Indigo.Tests.csproj
```

## Adding A New Exchange

### 1. Add symbol mappings to configuration

Add a new entry to the `Exchanges` section in `Indigo.Worker/appsettings.json`:

```json
{
  "Name": "NewExchange",
  "SymbolMappings": {
    "BTCUSD": "BTC-USDT",
    "ETHUSD": "ETH-USDT"
  }
}
```

The key is the exchange-specific symbol, the value is the canonical ticker used throughout the system.

### 2. Create the exchange client

Create a new class in `Indigo.Infrastructure/Exchanges/` that inherits from `BaseExchangeClient`:

```csharp
public sealed class NewExchangeClient : BaseExchangeClient
{
    public NewExchangeClient(
        ILogger<NewExchangeClient> logger,
        IReadOnlyCollection<string> symbols,
        TimeSpan maxReconnectDelay)
        : base(logger, symbols, maxReconnectDelay)
    {
    }

    public override string Name => ExchangeNames.NewExchange;

    protected override Uri BuildUri() =>
        new("wss://ws.newexchange.com/stream");

    protected override async Task OnConnectedAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        // Send subscription message(s). Leave empty if subscription is via URI parameters.
    }

    protected override IEnumerable<string> ExtractPayloads(string message)
    {
        // Parse the raw WebSocket message and yield individual tick payloads as JSON strings.
        // Skip non-trade messages (heartbeats, subscription confirmations, etc.).
    }

    public override bool TryParseRawTick(RawTick rawTick, out ParsedExchangeTick parsedTick)
    {
        // Parse rawTick.RawPayload and extract price, volume, symbol, timestamp.
        // Return true on success, false on parse failure.
    }
}
```

### 3. Register the exchange

**a)** Add the exchange name constant to `Indigo.Domain/Constants/ExchangeNames.cs`:

```csharp
public const string NewExchange = "NewExchange";
```

**b)** Register the client in the `ExchangeRegistrations` dictionary in `Indigo.Infrastructure/DependencyInjection/ExchangeIngestionServiceCollectionExtensions.cs`:

```csharp
[ExchangeNames.NewExchange] = Register<NewExchangeClient>(),
```

### 4. Verify

Rebuild, run via `docker compose up --build`, and confirm:
- Worker connects to the new exchange WebSocket
- Ticks appear in the database (`SELECT * FROM ticks ORDER BY exchange_ts DESC LIMIT 10`)
- The UI displays prices for the new exchange
- No parse errors or warnings in the worker logs
