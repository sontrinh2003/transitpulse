/** Disruptions Orange "!" shown next to a line that is delayed or disrupted. */
export function AlertIcon() {
  return (
    <svg className="alert-icon" role="img" aria-label="Service alert" viewBox="0 0 20 20" width="20" height="20">
      <circle cx="10" cy="10" r="10" fill="#FE5000" />
      <rect x="8.75" y="4" width="2.5" height="8" rx="1.25" fill="#fff" />
      <circle cx="10" cy="15" r="1.5" fill="#fff" />
    </svg>
  )
}
