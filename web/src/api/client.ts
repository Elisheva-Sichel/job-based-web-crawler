import type { CreateJobRequest, CreateJobResponse, Job, JobListItem, JobTree, Paged, PageLink } from './types'

/** Error with the HTTP status and, for 400s, the per-field messages from the API's ValidationProblemDetails. */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string[]>

  constructor(message: string, status: number, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

// Same origin: Vite proxies /api in dev, nginx in the container.
async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, {
      ...init,
      headers: { Accept: 'application/json', 'Content-Type': 'application/json', ...init.headers },
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('Cannot reach the server. Is the API running?', 0)
  }

  if (!response.ok) {
    const problem = (await response.json().catch(() => null)) as ProblemDetails | null
    const message = problem?.detail ?? problem?.title ?? `Request failed (${response.status})`
    throw new ApiError(message, response.status, problem?.errors ?? {})
  }

  return (await response.json()) as T
}

export const api = {
  createJob: (body: CreateJobRequest) =>
    request<CreateJobResponse>('/api/jobs', { method: 'POST', body: JSON.stringify(body) }),

  getJob: (jobId: string, signal?: AbortSignal) => request<Job>(`/api/jobs/${jobId}`, { signal }),

  getTree: (jobId: string, signal?: AbortSignal) => request<JobTree>(`/api/jobs/${jobId}/tree`, { signal }),

  getLinks: (jobId: string, pageId: number) => request<PageLink[]>(`/api/jobs/${jobId}/pages/${pageId}/links`),

  listJobs: (page: number, pageSize: number, signal?: AbortSignal) =>
    request<Paged<JobListItem>>(`/api/jobs?page=${page}&pageSize=${pageSize}`, { signal }),

  cancelJob: (jobId: string) => request<Job>(`/api/jobs/${jobId}/cancel`, { method: 'POST' }),
}

export const errorMessage = (error: unknown) =>
  error instanceof Error ? error.message : 'Something went wrong.'
