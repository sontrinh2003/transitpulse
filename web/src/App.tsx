import { useCallback, useState } from 'react'
import { Footer } from './components/Footer'
import { LineView } from './views/LineView'
import { NetworkView } from './views/NetworkView'

export default function App() {
  const [selected, setSelected] = useState<string | null>(null)
  const select = useCallback((routeId: string) => setSelected(routeId), [])

  return (
    <div className="app">
      <header className="masthead">
        <h1>TransitPulse</h1>
        <p>Melbourne metro trains, right now</p>
      </header>
      <main className="layout">
        <nav aria-label="Lines"><NetworkView selected={selected} onSelect={select} /></nav>
        <div className="detail">{selected && <LineView key={selected} routeId={selected} />}</div>
      </main>
      <Footer />
    </div>
  )
}
