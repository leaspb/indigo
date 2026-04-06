export type NormalizedTick = {
  source: string
  ticker: string
  price: number
  volume: number
  exchangeTimestamp: string
  receivedAt: string
  rawPayload: string
}

export type ExchangeStatusChangedEvent = {
  source: string
  isConnected: boolean
  timestamp: string
}

export type ConnectionStatus = 'connected' | 'reconnecting' | 'disconnected'
