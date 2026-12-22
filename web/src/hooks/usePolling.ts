import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, errorMessage } from '../api/client'

interface PollingResult<T> {
  data: T | null
  error: string | null
  loading: boolean
  /** Replace the data immediately (e.g. with the response of a cancel request). */
  setData: (value: T) => void
}

/**
 * Loads `fetcher` and repeats it every `intervalMs` while `shouldContinue(data)` is true.
 * - Errors are shown but polling continues (a restarting API should not break the page), except 404.
 * - Requests are aborted and timers cleared on unmount or when `key` changes.
 * - The next poll is scheduled only after the previous one finished, so requests never pile up.
 */
export function usePolling<T>(
  key: string,
  fetcher: (signal: AbortSignal) => Promise<T>,
  shouldContinue: (data: T) => boolean,
  intervalMs = 1500,
): PollingResult<T> {
  const [data, setData] = useState<T | null>(null)
  const [error, setError] = useState<string | null>(null)

  // Keep the latest callbacks without restarting the loop on every render.
  const fetcherRef = useRef(fetcher)
  const continueRef = useRef(shouldContinue)
  fetcherRef.current = fetcher
  continueRef.current = shouldContinue

  useEffect(() => {
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    setData(null)
    setError(null)

    const tick = async () => {
      try {
        const result = await fetcherRef.current(controller.signal)
        if (controller.signal.aborted) return
        setData(result)
        setError(null)
        if (!continueRef.current(result)) return
      } catch (e) {
        if (controller.signal.aborted) return
        setError(errorMessage(e))
        if (e instanceof ApiError && e.status === 404) return
      }
      timer = setTimeout(tick, intervalMs)
    }

    void tick()
    return () => {
      controller.abort()
      clearTimeout(timer)
    }
  }, [key, intervalMs])

  const replace = useCallback((value: T) => setData(value), [])

  return { data, error, loading: data === null && error === null, setData: replace }
}
