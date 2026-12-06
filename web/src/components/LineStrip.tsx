import { Fragment } from 'react'
import type { LineDetail, Section } from '../api'

export interface Stretch { from: string; to: string }

interface Props {
  line: LineDetail
  onStretch: (stretch: Stretch) => void
  onStation: (stationId: string, name: string) => void
  selectedStretch?: Stretch | null
  selectedStation?: string | null
}

export const needsAlternatives = (section: Section, threshold: number) =>
  section.state === 'busReplacement' || (section.avgDelayMinutes ?? 0) >= threshold

type Trigger = 'bus' | 'delay' | null

/**
 * Consecutive sections disrupted the same way form one stretch: one label and one
 * "Other ways to travel" button for South Yarra to Elsternwick, not one per section.
 */
function stretches(sections: Section[], threshold: number) {
  const trigger = (s: Section): Trigger =>
    s.state === 'busReplacement' ? 'bus' : needsAlternatives(s, threshold) ? 'delay' : null
  const result = new Map<number, { stretch: Stretch; trigger: Exclude<Trigger, null> }>()
  for (let i = 0; i < sections.length; i++) {
    const kind = trigger(sections[i])
    if (kind === null || (i > 0 && trigger(sections[i - 1]) === kind)) continue
    let end = i
    while (end + 1 < sections.length && trigger(sections[end + 1]) === kind) end++
    result.set(i, { stretch: { from: sections[i].fromStation, to: sections[end].toStation }, trigger: kind })
  }
  return result
}

function sectionLabel(section: Section, startsBusStretch: boolean) {
  if (section.state === 'busReplacement') return startsBusStretch ? 'Buses replace trains' : null
  if (section.avgDelayMinutes !== null && section.avgDelayMinutes >= 1) return `+${Math.round(section.avgDelayMinutes)} min`
  return null
}

/** The line drawn as a vertical track diagram: stations as stops, sections as track coloured by state. */
export function LineStrip({ line, onStretch, onStation, selectedStretch, selectedStation }: Props) {
  const starts = stretches(line.sections, line.alternativesThresholdMinutes)
  const sectionIndex = new Map(line.sections.map((s, i) => [s.fromStation, i]))
  const busStations = new Set(
    line.sections.filter((s) => s.state === 'busReplacement').flatMap((s) => [s.fromStation, s.toStation]),
  )

  return (
    <ol className="strip" aria-label={`${line.name} line, ${line.stations.length} stations`}>
      {line.stations.map((station, i) => {
        const index = i < line.stations.length - 1 ? sectionIndex.get(station.stationId) : undefined
        const section = index === undefined ? undefined : line.sections[index]
        const start = index === undefined ? undefined : starts.get(index)
        const label = section ? sectionLabel(section, start?.trigger === 'bus') : null
        const selected = start && selectedStretch &&
          selectedStretch.from === start.stretch.from && selectedStretch.to === start.stretch.to
        return (
          <Fragment key={station.stationId}>
            <li className={`stop${busStations.has(station.stationId) ? ' stop-bus' : ''}`}>
              <span className="node" aria-hidden="true" />
              <button
                type="button"
                className="stop-name"
                aria-pressed={selectedStation === station.stationId}
                onClick={() => onStation(station.stationId, station.name)}
              >
                {station.name}
              </button>
            </li>
            {section && (
              <li className={`track track-${section.state}${selected ? ' track-selected' : ''}`}>
                <span className="rail" aria-hidden="true" />
                <span className="track-text">
                  {label && <span className="track-label">{label}</span>}
                  {start && (
                    <button type="button" className="alt-button" onClick={() => onStretch(start.stretch)}>
                      Other ways to travel
                    </button>
                  )}
                </span>
              </li>
            )}
          </Fragment>
        )
      })}
    </ol>
  )
}
