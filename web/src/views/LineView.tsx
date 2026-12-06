import { useEffect, useRef, useState } from 'react'
import { api, formatTime, statusLabel } from '../api'
import { AlternativesPanel } from '../components/AlternativesPanel'
import { LineStrip, type Stretch } from '../components/LineStrip'
import { StationPanel } from '../components/StationPanel'
import { usePolling } from '../usePolling'

export function LineView({ routeId }: { routeId: string }) {
  const result = usePolling(() => api.line(routeId), [routeId])
  const [stretch, setStretch] = useState<Stretch | null>(null)
  const [station, setStation] = useState<{ id: string; name: string } | null>(null)
  const sideRef = useRef<HTMLDivElement>(null)

  // On narrow screens the panel sits below the diagram: bring it into view when it opens.
  useEffect(() => {
    if ((stretch || station) && window.matchMedia?.('(max-width: 900px)').matches)
      sideRef.current?.scrollIntoView?.({ behavior: 'smooth', block: 'start' })
  }, [stretch, station])

  if (result === null) return <p className="notice">Loading line…</p>
  if (result.kind === 'no-data') return <p className="notice">Waiting for data.</p>
  if (result.kind === 'error') return <p className="notice">{result.message}. Trying again every 30 seconds.</p>

  const line = result.data
  const nameOf = (id: string) => line.stations.find((s) => s.stationId === id)?.name ?? id

  return (
    <article className={`line status-${line.status}`} aria-labelledby="line-heading">
      <header className="line-head">
        <h2 id="line-heading">{line.name}</h2>
        <p className="line-status">{statusLabel[line.status]}</p>
        <dl className="ontime">
          <div><dt>On time today</dt><dd>{line.onTimeToday === null ? '–' : `${line.onTimeToday}%`}</dd></div>
          <div><dt>Last 7 days</dt><dd>{line.onTime7Days === null ? '–' : `${line.onTime7Days}%`}</dd></div>
        </dl>
        <p className="asof">Data as of {formatTime(line.generatedAt)}</p>
      </header>

      {line.sampleData && (
        <p className="sample">
          Sample data: this is a generated demonstration feed, not live information from Transport Victoria.
        </p>
      )}

      {line.stale && (
        <p role="status" className="stale">
          This line has not been updated since {formatTime(line.generatedAt)}. The live feed may be down; times below may be out of date.
        </p>
      )}

      {line.alerts.length > 0 && (
        <ul className="alerts" aria-label="Service alerts">
          {line.alerts.map((a) => (
            <li key={a.id}>
              <strong>{a.header}</strong>
              {a.description && a.description !== a.header && <span> {a.description}</span>}
              {a.activeUntil && <span className="until"> Until {formatTime(a.activeUntil)}.</span>}
            </li>
          ))}
        </ul>
      )}

      <div className="line-body">
        <LineStrip
          line={line}
          selectedStretch={stretch}
          selectedStation={station?.id ?? null}
          onStretch={(s) => { setStretch(s); setStation(null) }}
          onStation={(id, name) => { setStation({ id, name }); setStretch(null) }}
        />
        <div className="side" ref={sideRef}>
          {stretch && (
            <AlternativesPanel
              routeId={line.routeId}
              from={{ id: stretch.from, name: nameOf(stretch.from) }}
              to={{ id: stretch.to, name: nameOf(stretch.to) }}
              onClose={() => setStretch(null)}
            />
          )}
          {station && <StationPanel stationId={station.id} name={station.name} onClose={() => setStation(null)} />}
          {!stretch && !station && (
            <p className="hint">Choose a station for its next departures, or “Other ways to travel” on a disrupted stretch.</p>
          )}
        </div>
      </div>
    </article>
  )
}
