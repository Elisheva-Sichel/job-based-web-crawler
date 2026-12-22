import type { JobStatus, PageStatus } from '../api/types'

export function Loading({ text = 'Loading…' }: { text?: string }) {
  return (
    <p className="muted" role="status">
      {text}
    </p>
  )
}

export function ErrorBox({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div className="error" role="alert">
      <span>{message}</span>
      {onRetry && (
        <button type="button" onClick={onRetry}>
          Retry
        </button>
      )}
    </div>
  )
}

const PAGE_STATUS_LABEL: Record<PageStatus, string> = {
  Crawled: 'Crawled',
  SkippedNotHtml: 'Not HTML',
  Failed: 'Failed',
}

export function StatusBadge({ status }: { status: JobStatus | PageStatus }) {
  const label = status in PAGE_STATUS_LABEL ? PAGE_STATUS_LABEL[status as PageStatus] : status
  return <span className={`badge badge-${status.toLowerCase()}`}>{label}</span>
}

export function ProgressBar({ percent, label }: { percent: number; label: string }) {
  return (
    <div className="progress" role="progressbar" aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100}>
      <div className="progress-fill" style={{ width: `${percent}%` }} />
      <span className="progress-label">{label}</span>
    </div>
  )
}
