import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, errorMessage } from '../api/client'
import { isTerminal, type Job, type JobTree } from '../api/types'
import { ErrorBox, Loading, ProgressBar, StatusBadge } from '../components/Feedback'
import { PageTree } from '../components/PageTree'
import { formatDate, formatDuration, formatRatio, hostOf } from '../format'
import { usePolling } from '../hooks/usePolling'

export function JobDetailsPage() {
  const { jobId = '' } = useParams()
  const { data: job, error, loading, setData: setJob } = usePolling(
    jobId,
    (signal) => api.getJob(jobId, signal),
    (j) => !isTerminal(j.status),
  )

  if (loading) return <Loading text="Loading job…" />
  if (!job) return <ErrorBox message={error ?? 'Job not found.'} />

  return (
    <section>
      <h1>
        Job <code className="small">{job.jobId}</code>
      </h1>
      {error && <ErrorBox message={`Could not refresh: ${error}`} />}
      <JobSummary job={job} onCanceled={setJob} />
      <h2>Discovered pages</h2>
      {isTerminal(job.status) ? (
        <JobResults job={job} />
      ) : (
        <p className="muted">The tree appears when the crawl finishes. {job.summary.totalPages} page(s) saved so far.</p>
      )}
    </section>
  )
}

function JobSummary({ job, onCanceled }: { job: Job; onCanceled: (job: Job) => void }) {
  const [canceling, setCanceling] = useState(false)
  const [cancelError, setCancelError] = useState<string | null>(null)
  const { progress, summary } = job

  const cancel = async () => {
    setCanceling(true)
    setCancelError(null)
    try {
      onCanceled(await api.cancelJob(job.jobId))
    } catch (e) {
      setCancelError(errorMessage(e))
    } finally {
      setCanceling(false)
    }
  }

  return (
    <div className="card">
      <dl className="facts">
        <dt>URL</dt>
        <dd>
          <a href={job.url} target="_blank" rel="noreferrer">
            {job.url}
          </a>
        </dd>
        <dt>Status</dt>
        <dd>
          <StatusBadge status={job.status} />
          {!isTerminal(job.status) && (
            <button type="button" className="secondary" onClick={cancel} disabled={canceling}>
              {canceling ? 'Canceling…' : 'Cancel'}
            </button>
          )}
        </dd>
        {job.failureReason && (
          <>
            <dt>Failure</dt>
            <dd className="error-text">{job.failureReason}</dd>
          </>
        )}
        <dt>Created</dt>
        <dd>{formatDate(job.createdAt)}</dd>
        <dt>Started</dt>
        <dd>{formatDate(job.startedAt)}</dd>
        <dt>Completed</dt>
        <dd>{formatDate(job.completedAt)}</dd>
        <dt>Duration</dt>
        <dd>{formatDuration(job.startedAt, job.completedAt)}</dd>
        <dt>Settings</dt>
        <dd>
          max depth {job.maxDepth}, max {job.maxPages} pages
        </dd>
        <dt>Pages</dt>
        <dd>
          {summary.crawled} crawled, {summary.skippedNotHtml} not HTML, {summary.failed} failed · average ratio{' '}
          {formatRatio(summary.averageDomainLinkRatio)}
        </dd>
      </dl>

      {job.status === 'Pending' && <Loading text="Waiting for a worker to pick up the job…" />}
      {job.status === 'Running' && (
        <ProgressBar
          percent={progress.percent}
          label={`${progress.pagesProcessed} of ${progress.pagesDiscovered} discovered pages`}
        />
      )}
      {cancelError && <ErrorBox message={cancelError} />}
    </div>
  )
}

function JobResults({ job }: { job: Job }) {
  const [tree, setTree] = useState<JobTree | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    setError(null)
    api
      .getTree(job.jobId, controller.signal)
      .then(setTree)
      .catch((e) => !controller.signal.aborted && setError(errorMessage(e)))
    return () => controller.abort()
  }, [job.jobId, job.status, attempt])

  if (error) return <ErrorBox message={error} onRetry={() => setAttempt((a) => a + 1)} />
  if (!tree) return <Loading text="Loading pages…" />

  return (
    <>
      {job.status !== 'Completed' && tree.pageCount > 0 && (
        <p className="muted">Partial result: the job is {job.status.toLowerCase()}.</p>
      )}
      <p className="muted small">
        {tree.pageCount} page(s). Ratio = links to {hostOf(job.url)} (or the host it redirects to) / all links on the page.{' '}
        <Link to="/history">Back to history</Link>
      </p>
      <PageTree jobId={job.jobId} roots={tree.roots} baseHost={hostOf(job.url)} />
    </>
  )
}
