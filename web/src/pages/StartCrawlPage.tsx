import { type FormEvent, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError, api, errorMessage } from '../api/client'
import { ErrorBox } from '../components/Feedback'

const MAX_DEPTH = 5

export function StartCrawlPage() {
  const navigate = useNavigate()
  const [url, setUrl] = useState('')
  const [maxDepth, setMaxDepth] = useState(2)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({})

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    setFieldErrors({})
    try {
      const { jobId } = await api.createJob({ url: url.trim(), maxDepth })
      navigate(`/jobs/${jobId}`)
    } catch (e) {
      if (e instanceof ApiError && Object.keys(e.fieldErrors).length > 0) {
        setFieldErrors(e.fieldErrors)
      } else {
        setError(errorMessage(e))
      }
      setSubmitting(false)
    }
  }

  return (
    <section>
      <h1>Start a crawl</h1>
      <form onSubmit={submit} className="form" noValidate>
        <label>
          Website URL
          <input
            type="url"
            value={url}
            onChange={(e) => setUrl(e.target.value)}
            placeholder="https://example.com"
            required
            autoFocus
          />
          <FieldError messages={fieldErrors.url} />
        </label>

        <label>
          Max depth
          <input
            type="number"
            min={0}
            max={MAX_DEPTH}
            value={maxDepth}
            onChange={(e) => setMaxDepth(Number(e.target.value))}
          />
          <span className="muted small">0 = start page only. Default 2, maximum {MAX_DEPTH}.</span>
          <FieldError messages={fieldErrors.maxDepth} />
        </label>

        {error && <ErrorBox message={error} />}

        <button type="submit" disabled={submitting || url.trim() === ''}>
          {submitting ? 'Starting…' : 'Start Crawl'}
        </button>
      </form>
    </section>
  )
}

function FieldError({ messages }: { messages?: string[] }) {
  return messages?.length ? <span className="error-text">{messages.join(' ')}</span> : null
}
