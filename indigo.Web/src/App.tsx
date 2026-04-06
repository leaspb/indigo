import { useEffect, useRef, useState } from 'react'
import { fetchLatestQuotes } from './api'
import { getConnection } from './signalr'
import type {
  ConnectionStatus,
  ExchangeStatusChangedEvent,
  NormalizedTick,
} from './types'

const tickers = ['BTC-USDT', 'ETH-USDT', 'SOL-USDT', 'DOGE-USDT', 'TON-USDT']
const exchanges = ['Binance', 'Bybit', 'Kraken']
const priceDecimals: Record<string, number> = {
  'BTC-USDT': 2,
  'ETH-USDT': 2,
  'SOL-USDT': 3,
  'DOGE-USDT': 6,
  'TON-USDT': 4,
}
const buyUrls: Record<string, Partial<Record<string, string>>> = {
  Binance: {
    'BTC-USDT': 'https://www.binance.com/en/trade/BTC_USDT',
    'ETH-USDT': 'https://www.binance.com/en/trade/ETH_USDT',
    'SOL-USDT': 'https://www.binance.com/en/trade/SOL_USDT',
    'DOGE-USDT': 'https://www.binance.com/en/trade/DOGE_USDT',
    'TON-USDT': 'https://www.binance.com/en/trade/TON_USDT',
  },
  Bybit: {
    'BTC-USDT': 'https://www.bybit.com/trade/usdt/BTCUSDT',
    'ETH-USDT': 'https://www.bybit.com/trade/usdt/ETHUSDT',
    'SOL-USDT': 'https://www.bybit.com/trade/usdt/SOLUSDT',
    'DOGE-USDT': 'https://www.bybit.com/trade/usdt/DOGEUSDT',
    'TON-USDT': 'https://www.bybit.com/trade/usdt/TONUSDT',
  },
  Kraken: {
    'BTC-USDT': 'https://pro.kraken.com/app/trade/btc-usd',
    'ETH-USDT': 'https://pro.kraken.com/app/trade/eth-usd',
    'SOL-USDT': 'https://pro.kraken.com/app/trade/sol-usd',
    'DOGE-USDT': 'https://pro.kraken.com/app/trade/doge-usd',
  },
}

type QuoteCell = {
  tick: NormalizedTick
  flash: 'up' | 'down' | null
}

type QuoteState = Record<string, Partial<Record<string, QuoteCell>>>

function App() {
  const [quotes, setQuotes] = useState<QuoteState>({})
  const [, setExchangeStatus] = useState<Record<string, ConnectionStatus>>({
    Binance: 'disconnected',
    Bybit: 'disconnected',
    Kraken: 'disconnected',
  })
  const [, setHubStatus] = useState<ConnectionStatus>('disconnected')
  const [error, setError] = useState<string | null>(null)
  const tickEvents = useRef<number[]>([])
  const [, forceTickRateRender] = useState(0)

  useEffect(() => {
    let disposed = false
    const connection = getConnection()

    const mergeTick = (tick: NormalizedTick) => {
      tickEvents.current.push(Date.now())
      setQuotes((current) => {
        const tickerRow = current[tick.ticker] ?? {}
        const previous = tickerRow[tick.source]?.tick
        const flash =
          previous == null ? null : tick.price > previous.price ? 'up' : tick.price < previous.price ? 'down' : null

        return {
          ...current,
          [tick.ticker]: {
            ...tickerRow,
            [tick.source]: { tick, flash },
          },
        }
      })
    }

    const mergeSnapshot = async () => {
      try {
        const latest = await fetchLatestQuotes()
        if (disposed) {
          return
        }

        setQuotes(() => {
          const next: QuoteState = {}
          for (const tick of latest) {
            next[tick.ticker] = next[tick.ticker] ?? {}
            next[tick.ticker][tick.source] = { tick, flash: null }
          }
          return next
        })
        setError(null)
      } catch (snapshotError) {
        if (!disposed) {
          setError(snapshotError instanceof Error ? snapshotError.message : 'Failed to load latest quotes')
        }
      }
    }

    connection.off('OnTick')
    connection.off('OnExchangeStatus')
    connection.on('OnTick', (tick: NormalizedTick) => {
      mergeTick(tick)
    })
    connection.on('OnExchangeStatus', (event: ExchangeStatusChangedEvent) => {
      setExchangeStatus((current) => ({
        ...current,
        [event.source]: event.isConnected ? 'connected' : 'disconnected',
      }))
    })

    connection.onreconnecting(() => {
      setHubStatus('reconnecting')
    })

    connection.onreconnected(async () => {
      setHubStatus('connected')
      await mergeSnapshot()
    })

    connection.onclose(() => {
      setHubStatus('disconnected')
    })

    void (async () => {
      await mergeSnapshot()
      try {
        if (connection.state === 'Disconnected') {
          await connection.start()
        }
        if (!disposed) {
          setHubStatus('connected')
        }
      } catch (startError) {
        if (!disposed) {
          setHubStatus('disconnected')
          setError(startError instanceof Error ? startError.message : 'Failed to connect to live feed')
        }
      }
    })()

    return () => {
      disposed = true
    }
  }, [])

  useEffect(() => {
    const timer = window.setInterval(() => {
      const cutoff = Date.now() - 5000
      tickEvents.current = tickEvents.current.filter((entry) => entry >= cutoff)
      forceTickRateRender((value) => value + 1)
    }, 1000)

    return () => window.clearInterval(timer)
  }, [])

  const tickRate = (() => {
    const cutoff = Date.now() - 5000
    const active = tickEvents.current.filter((entry) => entry >= cutoff)
    return (active.length / 5).toFixed(1)
  })()

  return (
    <main className="shell">
      <section className="matrix">
        <header className="matrix__header">
          <div className="matrix__intro">
            <p className="eyebrow">Live Matrix</p>
            <p className="matrix__note">Best available price in each row is highlighted. Missing markets stay visible.</p>
          </div>
          <div className="metric">
            <span className="metric__label">Ticks/sec</span>
            <strong>{tickRate}</strong>
          </div>
        </header>

        <div className="table-wrap">
          <table className="quotes-table">
            <thead>
              <tr>
                <th>Ticker</th>
                {exchanges.map((exchange) => (
                  <th key={exchange}>{exchange}</th>
                ))}
                <th>Last Updated</th>
              </tr>
            </thead>
            <tbody>
              {tickers.map((ticker) => {
                const row = quotes[ticker] ?? {}
                const prices = exchanges
                  .map((exchange) => row[exchange]?.tick.price)
                  .filter((price): price is number => price != null)
                const bestPrice = prices.length > 0 ? Math.min(...prices) : null
                const lastUpdated = exchanges
                  .map((exchange) => row[exchange]?.tick.receivedAt)
                  .filter((value): value is string => Boolean(value))
                  .sort()
                  .at(-1)

                return (
                  <tr key={ticker}>
                    <th>{ticker}</th>
                    {exchanges.map((exchange) => {
                      const cell = row[exchange]
                      if (!cell) {
                        return (
                          <td key={exchange} className="quotes-table__empty">
                            —
                          </td>
                        )
                      }

                      const isBest = bestPrice != null && cell.tick.price === bestPrice
                      const flashClass = cell.flash ? `price--${cell.flash}` : ''
                      const buyUrl = buyUrls[exchange]?.[ticker]
                      const priceNode = (
                        <span className={`price ${flashClass} ${isBest ? 'price--best' : ''}`}>
                          {cell.tick.price.toFixed(priceDecimals[ticker] ?? 2)}
                        </span>
                      )

                      return (
                        <td key={exchange}>
                          {buyUrl ? (
                            <a
                              href={buyUrl}
                              target="_blank"
                              rel="noopener noreferrer"
                              className="price-link">
                              {priceNode}
                            </a>
                          ) : (
                            priceNode
                          )}
                        </td>
                      )
                    })}
                    <td>{lastUpdated ? new Date(lastUpdated).toLocaleTimeString() : '—'}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>

        {error ? <section className="error-banner">{error}</section> : null}
      </section>
    </main>
  )
}

export default App
