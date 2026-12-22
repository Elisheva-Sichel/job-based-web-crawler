# Implementation Plan — Job-based Web Crawler

Stack: .NET 8 · ASP.NET Core · Kafka (KRaft, Confluent.Kafka) · PostgreSQL · EF Core · React (Vite + TS) · xUnit · Docker Compose

Design: **one Kafka message per job**; the worker crawls breadth-first with bounded in-process concurrency
and persists every page as it goes (idempotent upserts). Topics: `crawl-jobs`, `crawl-jobs-retry`, `crawl-jobs-dlq`.

## Step 0 — Architecture skeleton
- [x] Solution + projects: `Crawler.Domain`, `Crawler.Infrastructure`, `Crawler.Api`, `Crawler.Worker`, `Crawler.UnitTests`, `Crawler.IntegrationTests`
- [x] Project references follow clean architecture (Domain ← Infrastructure ← Api/Worker)
- [x] React app scaffold (`web/`, Vite + TS)
- [x] Dockerfiles: API, Worker, Web (nginx, proxies `/api`)
- [x] `docker-compose.yml`: postgres, kafka (KRaft), kafka-init (creates topics), kafka-ui, api, worker, web
- [x] Config via appsettings + environment variables
- [x] `/health` on API and Worker; whole stack starts with `docker compose up --build`

## Step 1 — Domain
- [x] `UrlNormalizer` (relative → absolute, strip fragment, lowercase scheme/host, drop default port, http(s) only)
- [x] `PageLinks` — Domain Link Ratio (distinct links, 0 when no links)
- [x] HTML link extraction (`<a href>` only, `<base href>`) — AngleSharp, lives in Infrastructure behind `IHtmlLinkExtractor`
- [x] Entities (`CrawlJob`, `CrawledPage`, `PageEdge`) + `JobStatus` state transitions
- [x] Unit tests: normalization, ratio, link extraction, status transitions

## Step 2 — Persistence
- [x] EF Core `CrawlerDbContext`: `jobs`, `pages`, `page_edges` (snake_case, check constraints, xmin concurrency on jobs)
- [x] Unique keys: `pages(job_id, url)`, `page_edges` PK `(job_id, from_page_id, to_url)`
- [x] Indexes: `jobs(created_at desc, id desc)`; `pages(job_id, …)` covered by the unique index
- [x] `InitialCreate` migration
- [x] Migrations applied by a one-shot `migrator` compose service (API image with `--migrate`); `MigrateOnStartup` in Development
- [x] Idempotent `PageStore.SavePageAsync` (`INSERT … ON CONFLICT` + replace edges, one transaction)
- [x] `PageTree` (domain) builds the result tree from first-discovery parents
- [x] DB-backed tests with Testcontainers (idempotent upsert, tree position, progress, concurrency, history order)

## Step 3 — Crawl API
- [x] `POST /api/jobs` `{ url, maxDepth? }` → 202 `{ jobId }` + Location (validation, maxDepth 0–5)
- [x] `GET /api/jobs/{id}` status, timestamps, progress, page summary
- [x] `GET /api/jobs/{id}/tree` hierarchical result (partial while running)
- [x] `GET /api/jobs/{id}/pages/{pageId}/links` outgoing links of a page
- [x] `GET /api/jobs?page=&pageSize=` history, most recent first
- [x] `POST /api/jobs/{id}/cancel` (409 if already finished; retries on concurrency conflict)
- [x] Kafka producer (`CrawlJobRequested`, key = jobId, idempotent producer, acks=all); publish failure → job Failed + 503
- [x] ProblemDetails error mapping (400/404/409/503/500), correlation id middleware, JSON logs with scopes
- [x] Health: `/health/live`, `/health/ready` (Postgres + Kafka topic), Swagger at `/swagger`
- [x] API tests with WebApplicationFactory + in-memory fakes (13 tests)

## Step 4 — Crawl Worker
- [x] Kafka consumer, manual offset commit after processing (at-least-once); seek-back if retry/DLQ publish fails
- [x] Crawl engine: BFS per level, maxDepth, maxPages (200), bounded concurrency, same-host only, deterministic claims
- [x] HttpClient + resilience pipeline (total timeout → retry w/ jitter + Retry-After → attempt timeout); HTML-only by Content-Type; size cap
- [x] Persist pages/edges per page + progress counter; Running → Completed/Failed
- [x] Idempotency: terminal job skipped; Running job re-crawled with upserts → identical rows
- [x] Retry topic with attempt/notBefore (5s, 10s); DLQ for poison/exhausted/permanent, job marked Failed
- [x] Cancellation watcher (polls status) + max job duration
- [x] Structured logs with JobId/CorrelationId/Attempt scope; `/health/live` + `/health/ready`
- [x] Integration tests over local HTML fixtures (11) + message parsing / failure classification tests

## Step 5 — Frontend
- [x] Start Crawl screen (URL, maxDepth) → navigate to Job Details; field errors from the API's ValidationProblemDetails
- [x] Job Details: status, timestamps, duration, progress bar (polling 1.5s, stops at terminal), cancel button, summary
- [x] Tree view with ratios once finished (partial result for Failed/Canceled); outgoing links loaded on demand per page
- [x] History: paginated (page in URL), click/Enter opens job, auto-refresh while any job is active
- [x] Loading and error states (unreachable API, 404, retry button); `npm run build` + lint clean

## Step 6 — Quality & delivery
- [x] Integration test with local HTML fixtures (crawl engine end-to-end) — done in Step 4
- [x] End-to-end run on docker compose: happy path, duplicate message replay, cancel/409, validation, retry → DLQ, poison → DLQ
- [x] Fixes from the e2e run: Location header port (nginx), tree sibling order, 409 no longer logged as error
- [x] Local `demo-site` container to crawl without internet
- [x] README: run instructions, architecture, message schema, idempotency, retry/transient policy, DLQ, limitations, what first/cut/next
- [x] GitHub Actions: .NET build (warnings as errors) + tests incl. Testcontainers, web lint + build, docker compose build
