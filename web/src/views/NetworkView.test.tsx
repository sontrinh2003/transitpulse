import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { LineSummary } from '../api'
import { mockApi, sandringhamSummary } from '../testing'
import { NetworkView } from './NetworkView'

describe('NetworkView', () => {
  it('NetworkView_NoData_ShowsWaiting', async () => {
    mockApi({ '/api/lines': { status: 503, body: { error: 'no data yet' } } })
    render(<NetworkView selected={null} onSelect={() => {}} />)
    expect(await screen.findByText(/Waiting for data/)).toBeInTheDocument()
  })

  it('NetworkView_ListsLinesWithStatusAndOnTime', async () => {
    mockApi({ '/api/lines': { body: [sandringhamSummary] } })
    render(<NetworkView selected={null} onSelect={() => {}} />)
    expect(await screen.findByRole('button', { name: /Sandringham/ })).toHaveTextContent('Disrupted')
    expect(screen.getByText(/82% on time today/)).toBeInTheDocument()
  })

  it('NetworkView_LeftBarUsesLineColour', async () => {
    mockApi({ '/api/lines': { body: [sandringhamSummary] } })
    render(<NetworkView selected={null} onSelect={() => {}} />)
    expect(await screen.findByRole('button', { name: /Sandringham/ })).toHaveStyle({ borderLeftColor: '#F178AF' })
  })

  it('NetworkView_AlertShownOnlyWhenDelayedOrDisrupted', async () => {
    const line = (routeId: string, name: string, status: LineSummary['status']): LineSummary =>
      ({ routeId, name, status, onTimeToday: 90, onTime7Days: 90 })
    mockApi({
      '/api/lines': {
        body: [line('F', 'Frankston', 'normal'), line('S', 'Sandringham', 'disrupted'), line('W', 'Werribee', 'delayed')],
      },
    })
    render(<NetworkView selected="F" onSelect={() => {}} />)
    await screen.findByRole('button', { name: /Frankston/ })
    expect(screen.getAllByRole('img', { name: 'Service alert' })).toHaveLength(2)
    expect(screen.getByRole('button', { name: /Frankston/ }).querySelector('svg')).toBeNull()
  })
})
