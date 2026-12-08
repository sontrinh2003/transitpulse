import { describe, expect, it } from 'vitest'
import { lineColour } from './lineColours'

describe('lineColour', () => {
  it.each([
    ['Alamein', '#152C6B'], ['Belgrave', '#152C6B'], ['Glen Waverley', '#152C6B'], ['Lilydale', '#152C6B'],
    ['Craigieburn', '#FFBE00'], ['Upfield', '#FFBE00'],
    ['Cranbourne', '#279FD5'], ['Pakenham', '#279FD5'], ['Sunbury', '#279FD5'],
    ['Flemington Racecourse', '#95979A'],
    ['Frankston', '#028430'], ['Stony Point', '#028430'],
    ['Hurstbridge', '#BE1014'], ['Mernda', '#BE1014'],
    ['Sandringham', '#F178AF'], ['Werribee', '#F178AF'], ['Williamstown', '#F178AF'],
  ])('lineColour_OfficialPalette: %s', (name, colour) => {
    expect(lineColour(name)).toBe(colour)
  })

  it('lineColour_ToleratesLongerNamesAndCase', () => {
    expect(lineColour('Sandringham - City (Flinders Street)')).toBe('#F178AF')
    expect(lineColour('glen waverley line')).toBe('#152C6B')
  })

  it('lineColour_UnknownLine_IsNull', () => {
    expect(lineColour('Seymour')).toBeNull()
  })
})
