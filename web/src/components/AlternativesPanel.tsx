import { api } from '../api'
import { usePolling } from '../usePolling'

interface Props {
  routeId: string
  from: { id: string; name: string }
  to: { id: string; name: string }
  onClose: () => void
}

export function AlternativesPanel({ routeId, from, to, onClose }: Props) {
  const result = usePolling(() => api.alternatives(routeId, from.id, to.id), [routeId, from.id, to.id], 60_000)

  return (
    <section className="panel" aria-labelledby="alt-heading">
      <header className="panel-head">
        <h3 id="alt-heading">Between {from.name} and {to.name}</h3>
        <button type="button" className="close" onClick={onClose}>Close</button>
      </header>
      {result === null && <p className="notice">Looking for options…</p>}
      {result?.kind === 'error' && <p className="notice">{result.message}.</p>}
      {result?.kind === 'ok' && (
        <ul className="alternatives">
          {result.data.map((alt) => (
            <li key={alt.text} className={`alt alt-${alt.kind}`}>
              {alt.url ? <a href={alt.url} target="_blank" rel="noreferrer">{alt.text}</a> : alt.text}
            </li>
          ))}
        </ul>
      )}
      <p className="fineprint">Tram and bus routes are shown by where they stop, not by when: there is no live data for them here.</p>
    </section>
  )
}
