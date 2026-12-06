import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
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
})
