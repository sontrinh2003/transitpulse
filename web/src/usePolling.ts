import { useEffect, useState } from 'react'
import type { Result } from './api'

/** Loads now and every intervalMs, keeping the last good result on screen while refreshing. */
export function usePolling<T>(load: () => Promise<Result<T>>, deps: unknown[], intervalMs = 30_000) {
  const [result, setResult] = useState<Result<T> | null>(null)

  useEffect(() => {
    let active = true
    setResult(null)
    const run = async () => {
      const next = await load()
      if (active) setResult(next)
    }
    run()
    const timer = setInterval(run, intervalMs)
    return () => {
      active = false
      clearInterval(timer)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps)

  return result
}
