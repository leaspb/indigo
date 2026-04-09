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

## Current Status

Implemented in this repo:
- .NET solution and project structure
- core domain models, normalization, deduplication, and pipeline logic
- real public WebSocket clients for Binance, Bybit, and Kraken
- PostgreSQL-backed schema management and batch persistence
- Redis-backed latest-tick cache and pub/sub publisher
- API health endpoint, latest snapshot endpoint, and SignalR hub
- React/Vite UI for the quote matrix and exchange-status display
- Dockerfiles and compose wiring

## Phase 05 Validation

Run the acceptance validator from the repo root:

```bash
bash scripts/phase05-validate-runtime.sh
```

It validates:
- a 60-sample validation window whose average throughput is at or above `50 ticks/sec`
- at least one emitted rolling 10-second throughput sample at `100 ticks/sec` or more
- no `Unhandled exception` entries in worker or API logs during the run
- positive PostgreSQL row-count growth during the validation window

The validator uses compose and internal container probes, not host-published PostgreSQL or Redis ports. The worker emits a once-per-second rolling 10-second throughput signal, and the validator skips an initial warm-up segment before evaluating the 60-sample acceptance window. It runs the worker in `DOTNET_ENVIRONMENT=Validation`, which expands the checked-in real-exchange symbol set only for this acceptance run so the throughput contract is measured against a repeatable high-volume configuration. It prints an explicit pass/fail summary with throughput metrics and row-count evidence.

## Adding A New Exchange

1. Add `SymbolMappings` to the `Exchanges` section in the worker config.
2. Add a new `IExchangeClient` implementation for the target exchange's public stream and payload format.
3. Register it explicitly in [ServiceCollectionExtensions.cs](/Users/eugene/projects/indigo/Indigo.Infrastructure/DependencyInjection/ServiceCollectionExtensions.cs).
4. Verify the configured symbols flow through normalization, deduplication, publishing, and the UI snapshot/live update paths.
