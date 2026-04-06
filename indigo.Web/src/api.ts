import type { NormalizedTick } from './types'

export async function fetchLatestQuotes(): Promise<NormalizedTick[]> {
  const response = await fetch('/api/quotes/latest')
  if (!response.ok) {
    throw new Error(`Failed to fetch latest quotes: ${response.status}`)
  }

  return response.json() as Promise<NormalizedTick[]>
}
