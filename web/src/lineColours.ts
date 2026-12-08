/** Metro Trains Melbourne's line colours, grouped as the network groups its lines. */
const palette: { colour: string; lines: string[] }[] = [
  { colour: '#152C6B', lines: ['Alamein', 'Belgrave', 'Glen Waverley', 'Lilydale'] },
  { colour: '#FFBE00', lines: ['Craigieburn', 'Upfield'] },
  { colour: '#279FD5', lines: ['Cranbourne', 'Pakenham', 'Sunbury'] },
  { colour: '#95979A', lines: ['Flemington Racecourse'] },
  { colour: '#028430', lines: ['Frankston', 'Stony Point'] },
  { colour: '#BE1014', lines: ['Hurstbridge', 'Mernda'] },
  { colour: '#F178AF', lines: ['Sandringham', 'Werribee', 'Williamstown'] },
]

/**
 * The colour for a line, matched by name. Tolerates longer names from the timetable
 * ("Sandringham - City (Flinders Street)") by matching from the start of the name first.
 * Returns null for a line not in the palette.
 */
export function lineColour(name: string): string | null {
  const lower = name.trim().toLowerCase()
  const entries = palette.flatMap((p) => p.lines.map((line) => ({ line: line.toLowerCase(), colour: p.colour })))
  return (
    entries.find((e) => lower === e.line || lower.startsWith(`${e.line} `))?.colour ??
    entries.find((e) => new RegExp(`\\b${e.line}\\b`).test(lower))?.colour ??
    null
  )
}
