import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { Footer } from './Footer'

describe('Footer', () => {
  it('Footer_HasAttribution', () => {
    render(<Footer />)
    expect(screen.getByText(/Data: Transport Victoria, licensed under CC BY 4.0\./)).toBeInTheDocument()
  })
})
