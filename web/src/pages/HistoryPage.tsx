import { useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import { isTerminal } from '../api/types'
import { ErrorBox, Loading, StatusBadge } from '../components/Feedback'
import { formatDate, formatDuration } from '../format'
import { usePolling } from '../hooks/usePolling'

const PAGE_SIZE = 20

export function HistoryPage() {
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Number(params.get('page')) || 1)

  // Refresh while any listed job is still active, so statuses update without reloading.
  const { data, error, loading } = usePolling(
    `history-${page}`,
    (signal) => api.listJobs(page, PAGE_SIZE, signal),
    (result) => result.items.some((job) => !isTerminal(job.status)),
    3000,
  )

  const goTo = (target: number) => setParams({ page: String(target) })

  return (
    <section>
      <h1>History</h1>
      {loading && <Loading />}
      {error && <ErrorBox message={error} />}
      {data && data.items.length === 0 && <p className="muted">No crawl jobs yet.</p>}

      {data && data.items.length > 0 && (
        <>
          <table className="table">
            <thead>
              <tr>
                <th>URL</th>
                <th>Status</th>
                <th>Created</th>
                <th>Started</th>
                <th>Completed</th>
                <th>Duration</th>
                <th>Pages</th>
              </tr>
            </thead>
            <tbody>
              {/* "—" in Started/Completed means the job has not reached that point yet */}
              {data.items.map((job) => (
                <tr
                  key={job.jobId}
                  className="clickable"
                  tabIndex={0}
                  onClick={() => navigate(`/jobs/${job.jobId}`)}
                  onKeyDown={(e) => e.key === 'Enter' && navigate(`/jobs/${job.jobId}`)}
                >
                  <td className="url-cell" title={job.url}>
                    {job.url}
                  </td>
                  <td>
                    <StatusBadge status={job.status} />
                  </td>
                  <td className="nowrap">{formatDate(job.createdAt)}</td>
                  <td className="nowrap">{formatDate(job.startedAt)}</td>
                  <td className="nowrap">{formatDate(job.completedAt)}</td>
                  <td className="nowrap">{formatDuration(job.startedAt, job.completedAt)}</td>
                  <td>{job.pagesProcessed}</td>
                </tr>
              ))}
            </tbody>
          </table>

          <div className="pager">
            <button type="button" className="secondary" disabled={page <= 1} onClick={() => goTo(page - 1)}>
              Previous
            </button>
            <span className="muted">
              Page {data.page} of {Math.max(data.totalPages, 1)} · {data.totalCount} job(s)
            </span>
            <button type="button" className="secondary" disabled={page >= data.totalPages} onClick={() => goTo(page + 1)}>
              Next
            </button>
          </div>
        </>
      )}
    </section>
  )
}
