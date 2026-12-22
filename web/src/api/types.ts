// Mirrors src/Crawler.Api/Contracts/JobContracts.cs

export type JobStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Canceled'

export type PageStatus = 'Crawled' | 'SkippedNotHtml' | 'Failed'

export const TERMINAL_STATUSES: readonly JobStatus[] = ['Completed', 'Failed', 'Canceled']

export const isTerminal = (status: JobStatus) => TERMINAL_STATUSES.includes(status)

export interface CreateJobRequest {
  url: string
  maxDepth?: number
}

export interface CreateJobResponse {
  jobId: string
}

export interface Job {
  jobId: string
  url: string
  status: JobStatus
  maxDepth: number
  maxPages: number
  createdAt: string
  startedAt: string | null
  completedAt: string | null
  failureReason: string | null
  progress: { pagesDiscovered: number; pagesProcessed: number; percent: number }
  summary: {
    totalPages: number
    crawled: number
    skippedNotHtml: number
    failed: number
    averageDomainLinkRatio: number | null
  }
}

export interface JobListItem {
  jobId: string
  url: string
  status: JobStatus
  createdAt: string
  startedAt: string | null
  completedAt: string | null
  pagesProcessed: number
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface PageNode {
  pageId: number
  url: string
  depth: number
  status: PageStatus
  httpStatusCode: number | null
  domainLinkRatio: number | null
  outgoingLinkCount: number
  internalLinkCount: number
  error: string | null
  children: PageNode[]
}

export interface JobTree {
  jobId: string
  status: JobStatus
  pageCount: number
  roots: PageNode[]
}

export interface PageLink {
  url: string
  isInternal: boolean
}
