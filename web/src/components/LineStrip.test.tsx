import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { lineDetail, station } from '../testing'
import { LineStrip } from './LineStrip'

describe('LineStrip', () => {
  it('LineStrip_RendersStatesWithText', () => {
    const line = lineDetail()
    render(<LineStrip line={line} onStretch={() => {}} onStation={() => {}} />)
    expect(screen.getByText('+6 min')).toBeInTheDocument()
    expect(screen.getByText('Buses replace trains')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Flinders Street' })).toBeInTheDocument()
  })

  it('LineStrip_GroupsConsecutiveDisruptedSectionsIntoOneStretch', async () => {
    const line = lineDetail({
      stations: [station('A', 'Alpha'), station('B', 'Bravo'), station('C', 'Charlie'), station('D', 'Delta')],
      sections: [
        { fromStation: 'A', toStation: 'B', state: 'busReplacement', avgDelayMinutes: null },
        { fromStation: 'B', toStation: 'C', state: 'busReplacement', avgDelayMinutes: null },
        { fromStation: 'C', toStation: 'D', state: 'normal', avgDelayMinutes: null },
      ],
    })
    const onStretch = vi.fn()
    render(<LineStrip line={line} onStretch={onStretch} onStation={() => {}} />)

    expect(screen.getAllByText('Buses replace trains')).toHaveLength(1)
    const buttons = screen.getAllByRole('button', { name: /Other ways to travel/ })
    expect(buttons).toHaveLength(1)
    await userEvent.click(buttons[0])
    expect(onStretch).toHaveBeenCalledWith({ from: 'A', to: 'C' })
  })
})
