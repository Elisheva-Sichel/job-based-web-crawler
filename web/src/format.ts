export const formatDate = (iso: string | null) => (iso ? new Date(iso).toLocaleString() : '—')

export function formatDuration(from: string | null, to: string | null): string {
  if (!from) return '—'
  const ms = (to ? new Date(to) : new Date()).getTime() - new Date(from).getTime()
  if (ms < 1000) return `${Math.max(ms, 0)} ms`
  const seconds = Math.round(ms / 1000)
  return seconds < 60 ? `${seconds} s` : `${Math.floor(seconds / 60)} min ${seconds % 60} s`
}

export const formatRatio = (ratio: number | null) => (ratio === null ? '—' : ratio.toFixed(2))

/** Same-host URLs are shown as path only, to keep the tree readable. */
export function shortUrl(url: string, baseHost: string): string {
  try {
    const parsed = new URL(url)
    return parsed.host === baseHost ? `${parsed.pathname}${parsed.search}` : url
  } catch {
    return url
  }
}

export const hostOf = (url: string) => {
  try {
    return new URL(url).host
  } catch {
    return ''
  }
}
