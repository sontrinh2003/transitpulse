import { api, formatTime, type Departure } from '../api'
import { usePolling } from '../usePolling'

interface Props {
  stationId: string
  name: string
  onClose: () => void
}

function status(d: Departure) {
  if (d.cancelled) return 'Cancelled'
  if (d.delayMinutes === null) return 'Scheduled'
  if (d.delayMinutes <= 0) return 'On time'
  return `${d.delayMinutes} min late`
}

/** Next departures, styled after a platform display board. */
export function StationPanel({ stationId, name, onClose }: Props) {
  const result = usePolling(() => api.departures(stationId), [stationId])

  return (
    <section className="board" aria-labelledby="board-heading">
      <header className="panel-head">
        <h3 id="board-heading">{name}</h3>
        <button type="button" className="close" onClick={onClose}>Close</button>
      </header>
      {result === null && <p>Loading departures…</p>}
      {result?.kind === 'error' && <p>{result.message}.</p>}
      {result?.kind === 'ok' && result.data.length === 0 && <p>No departures in the next hour.</p>}
      {result?.kind === 'ok' && result.data.length > 0 && (
        <table>
          <caption className="visually-hidden">Departures in the next hour</caption>
          <thead>
            <tr><th scope="col">Time</th><th scope="col">To</th><th scope="col">Status</th></tr>
          </thead>
          <tbody>
            {result.data.map((d) => (
              <tr key={d.tripId} className={d.cancelled ? 'cancelled' : undefined}>
                <td>{formatTime(d.expectedAt ?? d.scheduledAt)}</td>
                <td>{d.headsign}<span className="board-line">{d.lineName} line</span></td>
                <td>{status(d)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
