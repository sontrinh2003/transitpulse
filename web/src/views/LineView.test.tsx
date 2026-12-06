import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { lineDetail, mockApi } from '../testing'
import { LineView } from './LineView'

describe('LineView', () => {
  it('LineView_ShowsAlternativesOnlyWhenTriggered', async () => {
    mockApi({
      '/api/lines/2-SHM': {
        body: lineDetail({
          sections: [
            { fromStation: 'FSS', toStation: 'RMD', state: 'delayed', avgDelayMinutes: 16 },
            { fromStation: 'RMD', toStation: 'SYR', state: 'delayed', avgDelayMinutes: 6 },
            { fromStation: 'SYR', toStation: 'PRA', state: 'busReplacement', avgDelayMinutes: null },
          ],
        }),
      },
    })
    render(<LineView routeId="2-SHM" />)
    const buttons = await screen.findAllByRole('button', { name: /Other ways to travel/ })
    expect(buttons).toHaveLength(2) // the 16-minute stretch and the bus stretch, not the 6-minute one
  })

  it('StaleBanner_ShowsWhenStale', async () => {
    mockApi({ '/api/lines/2-SHM': { body: lineDetail({ stale: true }) } })
    render(<LineView routeId="2-SHM" />)
    expect(await screen.findByRole('status')).toHaveTextContent(/not been updated since/)
  })

  it('LineView_SampleData_IsLabelled', async () => {
    mockApi({ '/api/lines/2-SHM': { body: lineDetail({ sampleData: true }) } })
    render(<LineView routeId="2-SHM" />)
    expect(await screen.findByText(/Sample data/)).toBeInTheDocument()
  })

  it('LineView_LiveData_NoSampleLabel', async () => {
    mockApi({ '/api/lines/2-SHM': { body: lineDetail({ sampleData: false }) } })
    render(<LineView routeId="2-SHM" />)
    await screen.findByText(/Data as of/)
    expect(screen.queryByText(/Sample data/)).not.toBeInTheDocument()
  })

  it('LineView_ShowsDataTimeInMelbourne', async () => {
    mockApi({ '/api/lines/2-SHM': { body: lineDetail({ generatedAt: '2026-12-07T06:42:00Z' }) } })
    render(<LineView routeId="2-SHM" />)
    expect(await screen.findByText(/Data as of 5:42\s?pm/)).toBeInTheDocument()
  })
})
