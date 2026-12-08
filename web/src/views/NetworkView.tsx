import { useEffect } from 'react'
import { api, statusLabel } from '../api'
import { AlertIcon } from '../components/AlertIcon'
import { lineColour } from '../lineColours'
import { usePolling } from '../usePolling'

interface Props {
  selected: string | null
  onSelect: (routeId: string) => void
}

const rank = { disrupted: 0, delayed: 1, normal: 2 } as const

export function NetworkView({ selected, onSelect }: Props) {
  const result = usePolling(api.lines, [])

  // Open the worst-affected line first.
  useEffect(() => {
    if (selected === null && result?.kind === 'ok' && result.data.length > 0) {
      const worst = [...result.data].sort((a, b) => rank[a.status] - rank[b.status])[0]
      onSelect(worst.routeId)
    }
  }, [result, selected, onSelect])

  if (result === null) return <p className="notice">Loading lines…</p>
  if (result.kind === 'no-data')
    return <p className="notice">Waiting for data. Lines appear here once the Worker has finished its first poll.</p>
  if (result.kind === 'error')
    return <p className="notice">{result.message}. Trying again every 30 seconds.</p>

  return (
    <ul className="network" aria-label="Lines">
      {result.data.map((line) => {
        const colour = lineColour(line.name)
        return (
        <li key={line.routeId}>
          <button
            type="button"
            className={`network-line status-${line.status}`}
            aria-pressed={selected === line.routeId}
            onClick={() => onSelect(line.routeId)}
            style={colour ? { borderLeftColor: colour } : undefined}
          >
            <span className="network-name">
              {line.name}
              {line.status !== 'normal' && <AlertIcon />}
            </span>
            <span className="network-status">{statusLabel[line.status]}</span>
            <span className="network-ontime">
              {line.onTimeToday === null ? 'No arrivals recorded yet today' : `${line.onTimeToday}% on time today`}
            </span>
          </button>
        </li>
        )
      })}
    </ul>
  )
}
