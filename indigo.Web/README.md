# Web UI

React + TypeScript + Vite SPA that displays a real-time quote matrix of cryptocurrency exchange prices.

## Architecture

- Connects to the Indigo API via SignalR (`@microsoft/signalr`) for live tick updates
- Fetches initial snapshot via REST (`/api/quotes/latest`)
- Displays prices for BTC-USDT, ETH-USDT, SOL-USDT, DOGE-USDT, and TON-USDT across all configured exchanges
- Flash-highlights price changes and marks best prices per ticker

## Development

```bash
npm install
npm run dev      # dev server with HMR
npm run build    # production build → dist/
npm run lint     # ESLint
```

## Docker

The UI is containerized via `Dockerfile` and served by nginx in `docker compose up`.
