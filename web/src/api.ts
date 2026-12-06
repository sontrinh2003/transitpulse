// Shapes returned by the TransitPulse API. The app always calls the relative path /api.

export type LineStatus = 'normal' | 'delayed' | 'disrupted'
export type SectionState = 'normal' | 'delayed' | 'busReplacement'

export interface LineSummary {
  routeId: string
  name: string
  status: LineStatus
  onTimeToday: number | null
  onTime7Days: number | null
}

export interface Station { stationId: string; name: string; lat: number; lon: number }

export interface Section {
  fromStation: string
  toStation: string
  state: SectionState
  avgDelayMinutes: number | null
}

export interface Alert {
  id: string
  header: string
  description: string
  routeIds: string[]
  stationIds: string[]
  isBusReplacement: boolean
  activeUntil: string | null
}

export interface LineDetail extends LineSummary {
  stations: Station[]
  sections: Section[]
  alerts: Alert[]
  generatedAt: string
  stale: boolean
  alternativesThresholdMinutes: number
  /** True when the Worker is replaying sample feeds rather than reading Transport Victoria live. */
  sampleData: boolean
}

export interface Alternative { kind: 'bus-replacement' | 'train' | 'nearby' | 'planner'; text: string; url: string | null }

export interface Departure {
  tripId: string
  routeId: string
  lineName: string
  headsign: string
  scheduledAt: string
  delayMinutes: number | null
  expectedAt: string | null
  cancelled: boolean
}

export type Result<T> =
  | { kind: 'ok'; data: T }
  | { kind: 'no-data' }
  | { kind: 'error'; message: string }

export async function getJson<T>(path: string): Promise<Result<T>> {
  try {
    const response = await fetch(path)
    if (response.status === 503) return { kind: 'no-data' }
    if (!response.ok) return { kind: 'error', message: `The API answered ${response.status}` }
    return { kind: 'ok', data: (await response.json()) as T }
  } catch {
    return { kind: 'error', message: 'Could not reach the API' }
  }
}

export const api = {
  lines: () => getJson<LineSummary[]>('/api/lines'),
  line: (routeId: string) => getJson<LineDetail>(`/api/lines/${encodeURIComponent(routeId)}`),
  alternatives: (routeId: string, from: string, to: string) =>
    getJson<Alternative[]>(`/api/lines/${encodeURIComponent(routeId)}/alternatives?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`),
  departures: (stationId: string) =>
    getJson<Departure[]>(`/api/stops/${encodeURIComponent(stationId)}/departures`),
}

const melbourneTime = new Intl.DateTimeFormat('en-AU', {
  timeZone: 'Australia/Melbourne', hour: 'numeric', minute: '2-digit', hour12: true,
})

/** "5:42 pm", always in Melbourne time whatever the viewer's own time zone. */
export const formatTime = (iso: string) => melbourneTime.format(new Date(iso))

export const statusLabel: Record<LineStatus, string> = {
  normal: 'Good service',
  delayed: 'Delays',
  disrupted: 'Disrupted',
}
