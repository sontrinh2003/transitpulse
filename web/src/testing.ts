import { vi } from 'vitest'
import type { LineDetail, LineSummary } from './api'

/** Replaces fetch with canned responses by URL path (exact match). */
export function mockApi(routes: Record<string, { status?: number; body: unknown }>) {
  const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
    const path = typeof input === 'string' ? input : input.toString()
    const route = routes[path]
    if (!route) return new Response(JSON.stringify({ error: 'not mocked' }), { status: 404 })
    return new Response(JSON.stringify(route.body), {
      status: route.status ?? 200,
      headers: { 'Content-Type': 'application/json' },
    })
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

export const station = (id: string, name: string) => ({ stationId: id, name, lat: 0, lon: 0 })

export const sandringhamSummary: LineSummary = {
  routeId: '2-SHM', name: 'Sandringham', status: 'disrupted', onTimeToday: 82, onTime7Days: 88,
}

export function lineDetail(overrides: Partial<LineDetail> = {}): LineDetail {
  return {
    routeId: '2-SHM',
    name: 'Sandringham',
    status: 'disrupted',
    stations: [station('FSS', 'Flinders Street'), station('RMD', 'Richmond'), station('SYR', 'South Yarra'), station('PRA', 'Prahran')],
    sections: [
      { fromStation: 'FSS', toStation: 'RMD', state: 'normal', avgDelayMinutes: 1.2 },
      { fromStation: 'RMD', toStation: 'SYR', state: 'delayed', avgDelayMinutes: 6.0 },
      { fromStation: 'SYR', toStation: 'PRA', state: 'busReplacement', avgDelayMinutes: null },
    ],
    alerts: [{ id: 'a1', header: 'Buses replace trains between South Yarra and Prahran', description: 'Due to works.', routeIds: ['2-SHM'], stationIds: ['SYR', 'PRA'], isBusReplacement: true, activeUntil: null }],
    generatedAt: '2026-12-07T06:42:00Z',
    stale: false,
    onTimeToday: 82,
    onTime7Days: 88,
    alternativesThresholdMinutes: 15,
    sampleData: false,
    ...overrides,
  }
}
