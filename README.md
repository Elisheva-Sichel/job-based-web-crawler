# Job-based Web Crawler

[![CI](https://github.com/Elisheva-Sichel/job-based-web-crawler/actions/workflows/ci.yml/badge.svg)](https://github.com/Elisheva-Sichel/job-based-web-crawler/actions/workflows/ci.yml)

Submit a URL, a worker crawls it asynchronously through Kafka, and a React UI shows live progress,
the tree of discovered pages and each page's **Domain Link Ratio**.

**Stack:** .NET 8 / ASP.NET Core (minimal APIs) · Kafka (KRaft) · PostgreSQL 16 + EF Core · React 18 + Vite + TypeScript · xUnit + Testcontainers · Docker Compose · GitHub Actions

---

## 1. Run it

Requirements: Docker Desktop. Nothing else.

```bash
docker compose up --build
```

| What | URL |
|---|---|
| **Web UI** | http://localhost:3000 |
| Crawl API + Swagger | http://localhost:5000/swagger |
| API health | http://localhost:5000/health (`/health/live`, `/health/ready`) |
| Worker health | http://localhost:500X/health — Docker gives each worker replica a free port from 5001–5003; `docker compose ps worker` shows which |
| Kafka UI (topics, messages, DLQ) | http://localhost:8085 |
| Database UI (Adminer: tables, rows, SQL) | http://localhost:8089 — system *PostgreSQL*, server `postgres`, user/password/database `crawler` |
| Demo site (to crawl offline) | http://localhost:8088 — crawl it as **`http://demo-site/`** |

Try it: open the UI, enter `http://demo-site/` (a small local site with internal, external, broken and PDF links) or any public site, and click **Start Crawl**.

```bash
# The same from the command line
curl -i -X POST localhost:5000/api/jobs -H "Content-Type: application/json" -d '{"url":"http://demo-site/","maxDepth":2}'
curl localhost:5000/api/jobs/<jobId>
curl localhost:5000/api/jobs/<jobId>/tree
```

Startup order is enforced by health checks: Postgres and Kafka → `migrator` (applies EF migrations, exits) and `kafka-init` (creates topics, exits) → API and Worker → Web.

### Scaling the worker

```bash
docker compose up -d --scale worker=3     # 1–3 workers; topics have 3 partitions, a 4th worker would idle
docker compose exec kafka /opt/kafka/bin/kafka-consumer-groups.sh --bootstrap-server localhost:9092 \
  --describe --group crawl-worker         # who owns which partition, and the lag
```

- All workers are in one consumer group, `crawl-worker`. The `Range` assignor splits **each topic** evenly, so with 3 workers each owns one `crawl-jobs` partition and one `crawl-jobs-retry` partition.
- `CooperativeSticky` was tried first. It balances only the *total* across both topics, and it left one worker with no `crawl-jobs` partition.
- Scaling down is safe. A stopped worker leaves the group cleanly. Its in-flight job is not committed, so it is redelivered to another worker and re-crawled idempotently.
- Verified: 6 jobs submitted at once were processed by all 3 workers (2/1/3, by the hash of `jobId`).

### Tests

```bash
dotnet test Crawler.sln        # 152 tests; the Postgres tests need Docker running (Testcontainers)
cd web && npm ci && npm run lint && npm run build
```

### Developing without containers for the .NET services

```bash
docker compose up -d postgres kafka kafka-init demo-site
dotnet run --project src/Crawler.Api        # migrates on startup in Development
dotnet run --project src/Crawler.Worker
cd web && npm install && npm run dev        # http://localhost:5173, proxies /api to localhost:5000
```

---

## 2. Architecture

```
 Browser ──► web (nginx: React SPA, proxies /api)
                │
                ▼
          Crawl API ──(1) INSERT job (Pending)────────────────► PostgreSQL
          (Service A)──(2) publish CrawlJobRequested ─┐            ▲   jobs
                                                      ▼            │   pages
                                          Kafka  crawl-jobs        │   page_edges
                                                 crawl-jobs-retry  │
                                                 crawl-jobs-dlq    │
                                                      │            │
                                                      ▼            │
                                          Crawl Worker ────────────┘
                                          (Service B)  fetch → parse → ratio → upsert page + edges
```

| Project | Responsibility | Depends on |
|---|---|---|
| `Crawler.Domain` | Business rules, no I/O: `UrlNormalizer`, `PageLinks` (ratio), `CrawlJob` state machine, `PageTree`, repository ports | — |
| `Crawler.Infrastructure` | EF Core/Postgres (schema, migrations, idempotent upserts), Kafka publisher + message contract, AngleSharp HTML parser, shared health checks | Domain |
| `Crawler.Api` | REST endpoints, validation → ProblemDetails, correlation id, publishes jobs | Infrastructure |
| `Crawler.Worker` | Kafka consumer (retry/DLQ), crawl engine, HTTP fetching with resilience | Infrastructure |
| `web/` | React UI: Start Crawl, Job Details (polling + tree), History | API over HTTP |

### Key architectural choices

1. **One Kafka message per job, not per page.** The worker crawls breadth-first, fetching up to 4 pages at a time inside one job. One message per page sounds more event-driven, but with Kafka it gains little:
   - If page messages were keyed by job, they would all land on one partition, so one consumer: no more parallelism than now.
   - Keyed by URL instead, one job's pages would spread over workers, but then "visit each URL once", the page limit and the depth limit become shared state that every worker must check in the database for every link.
   - Knowing when a job is finished would need a distributed "pages still in flight" counter, and the BFS order (and so a reproducible tree under the page limit) would be lost.

   With one message per job, completion is simply "the BFS finished", and redelivery means re-running one idempotent crawl. Different jobs still run in parallel across 3 partitions and any number of worker containers. *Trade-off:* one big job cannot be spread over several workers, and a crash re-crawls the job from the start instead of resuming. Per-page messages would be the right move for very large crawls (thousands of pages per job).
2. **The worker writes results directly to the database.** It does not send result events back for the API to store. That means fewer moving parts and fewer chances for things to get out of sync. *Trade-off:* both services share one schema. The API owns the migrations, through the one-shot `migrator`.
3. **Breadth-first crawl, one level at a time, with a fixed claim order.** Pages within a depth level are fetched in parallel and saved as soon as each finishes. The next level's URLs are claimed *between* levels, in the order the links were found. So the same input always gives the same page set and the same parents, even under the page limit. That is what makes a re-run reproduce identical rows.
4. **The domain has no dependencies.** HTML parsing sits behind `IHtmlLinkExtractor` and storage behind `IJobRepository` / `IPageStore`, so all crawl rules can be unit-tested without I/O.
5. **Polling (1.5 s), not SignalR or SSE.** Polling is allowed by the assignment and is the most robust choice for a small UI. Polling stops once the job reaches a final status.

---

## 3. API

| Method & path | Result |
|---|---|
| `POST /api/jobs` `{ "url": string, "maxDepth"?: number }` | **202** `{ jobId }` + `Location` · 400 invalid · 503 broker unavailable |
| `GET /api/jobs/{jobId}` | Status, timestamps, failure reason, progress `{ pagesDiscovered, pagesProcessed, percent }`, summary (counts by page status, average ratio) |
| `GET /api/jobs/{jobId}/tree` | `{ roots: [ { url, depth, status, domainLinkRatio, outgoingLinkCount, internalLinkCount, children: [...] } ] }`. Works while running (partial) |
| `GET /api/jobs/{jobId}/pages/{pageId}/links` | Outgoing links of one page, each with `isInternal` |
| `GET /api/jobs?page=1&pageSize=20` | History, most recent first; `pageSize` 1–100 |
| `POST /api/jobs/{jobId}/cancel` | 200 · 404 · **409** if already finished |

- **Errors** are RFC 7807 ProblemDetails. Validation errors are keyed by field (`errors.url`, `errors.maxDepth`).
- **Enums** are strings in JSON.
- **Correlation id:** `X-Correlation-Id` is accepted (or generated), echoed back in the response, and passed on to the worker.

**Status lifecycle:** `Pending → Running → Completed | Failed | Canceled`. Also `Pending → Canceled | Failed`. Terminal statuses never change. This is enforced in `JobStatusRules` and by optimistic concurrency.

---

## 4. Crawling rules

| Rule | Implementation |
|---|---|
| HTML only | Decided by `Content-Type` (`text/html`, `application/xhtml+xml`) from the **headers**. Other resources are recorded as `SkippedNotHtml` without downloading the body |
| Depth | Start page = depth 0; default `maxDepth` 2 (allowed 0–5). Pages at `maxDepth` are fetched and analyzed, but their links are not followed |
| What is followed | Only links on the **starting host**. External links are still stored as edges and counted in the ratio |
| Normalization | Resolve relative links (also `../`, `//host/x`, `<base href>`); drop the `#fragment`; lowercase scheme and host; drop the default port, user info and an empty `?`; keep the query; max 2048 chars |
| Duplicates | Each normalized URL is crawled **once per job**. A link to an already-seen page becomes an edge only |
| Limits | `MaxPagesPerJob` 200 (API config), 4 concurrent fetches, 10 s per HTTP attempt, 2 MB max HTML, 15 min max per job |
| HTTP retries | Polly v8 pipeline: total timeout → retry (2×, exponential + jitter, honors `Retry-After`) → per-attempt timeout. Retries on network errors, timeouts, 408, 429 and 5xx. **TLS/certificate failures are not retried.** No circuit breaker, because one HTTP client serves every crawled host |
| Redirects | Followed (max 5). Relative links resolve against the final URL; the page row keeps the requested URL. A start page that redirects to its `www.` variant (or back) makes that host internal too; other hosts do not |

### Domain Link Ratio

`ratio = internal links / total links`, computed over the page's **distinct normalized http(s) links**.

- `mailto:`, `tel:`, `javascript:` and other non-http(s) links are not counted at all.
- A page with no links gets 0.
- "Internal" means the link's host equals the **job's starting host** (exact, case-insensitive match), or its `www.` variant when the start page redirected there (see Assumptions). The ratio therefore depends on the job, not only on the page.
- It is computed in `PageLinks.Analyze` and covered by unit tests.

Example (`http://demo-site/`):

```
links: /about, /blog/#top, http://demo-site/about, https://github.com/, mailto:…, /blog/, /files/report.pdf, /missing
distinct http(s): /about, /blog/, github.com, /files/report.pdf, /missing  → 5 total, 4 internal → ratio 0.80
```

---

## 5. Data model & SQL performance

```sql
jobs       (id uuid PK, url, starting_host, max_depth, max_pages, status, created_at, started_at, completed_at,
            failure_reason, pages_discovered, pages_processed)                    -- + xmin as concurrency token
pages      (id bigint identity PK, job_id FK→jobs CASCADE, url, depth, parent_page_id FK→pages, status,
            http_status_code, outgoing_link_count, internal_link_count, domain_link_ratio, error, crawled_at)
page_edges (job_id FK, from_page_id FK→pages CASCADE, to_url, is_internal,  PK (job_id, from_page_id, to_url))
```

| Index or constraint | Why |
|---|---|
| `UNIQUE pages(job_id, url)` | The **idempotency key** for upserts. Because `job_id` is the leading column, it also serves "all pages of a job" (tree, summary), so no separate index is needed |
| `PK page_edges(job_id, from_page_id, to_url)` | A natural key, so duplicate edges are impossible. It also serves "links of a page" |
| `ix_jobs_created_at_id (created_at DESC, id DESC)` | Matches the history `ORDER BY` exactly. `id` breaks ties, so paging is stable |
| CHECK constraints | Status values, `max_depth` 0–5, ratio within [0, 1], `pages_processed ≤ pages_discovered`. The database protects the invariants even against a buggy writer |
| `xmin` row version on `jobs` | Optimistic concurrency between the API (cancel) and the worker (start/complete), with no extra column |

Other choices:
- **All links of a page are written in one round trip.** `INSERT … SELECT FROM unnest(@urls, @flags)` runs in the same transaction as the page upsert. Transient database errors are retried as one unit by Npgsql's execution strategy.
- **Progress is a single atomic statement:** `UPDATE … SET x = GREATEST(x, @n) WHERE status = 'Running'`. It never goes backwards and never touches a finished job.
- **The tree comes from one indexed query plus an O(n) build in memory.** At most `MaxPages` rows (200) are loaded, and HTML is never stored. Edges are loaded per page, on demand.
- **Status is stored as text** (with a CHECK constraint) rather than an int. It costs a few bytes and keeps the table readable in `psql`.

---

## 6. Event-driven design

### Topics

| Topic | Producer | Purpose |
|---|---|---|
| `crawl-jobs` | API | New jobs. Key = `jobId`, so a job's messages stay in order on one partition |
| `crawl-jobs-retry` | Worker | Transient failures, with `attempt` and `notBefore` for backoff |
| `crawl-jobs-dlq` | Worker | Poison messages and messages whose retries are exhausted. The **original** payload is kept, plus reason headers |

All topics have 3 partitions and are created explicitly by `kafka-init` (auto-create is off).

### Message schema: `CrawlJobRequested` (v1, JSON)

```json
{
  "schemaVersion": 1,
  "messageId": "04cf6a54-…",            // new id per publish (retries get a new one)
  "jobId": "c820d7a8-…",
  "url": "http://demo-site/",
  "maxDepth": 2,
  "maxPages": 200,
  "correlationId": "e2e-happy-1",        // from X-Correlation-Id; appears in API and worker logs
  "requestedAt": "2026-12-22T10:31:59.906Z",
  "attempt": 1,                          // 1 = first delivery
  "notBefore": null,                     // set on retries: do not process before this time
  "lastError": null                      // set on retries
}
```

Headers: `message-type: crawl.job.requested`, `schema-version`, `correlation-id`, `attempt`. DLQ messages also carry `dlq-reason`, `original-topic`, `original-partition` and `original-offset`.

The **database row is the source of truth.** The worker always re-reads the job. The message carries the parameters only so that it is self-describing in Kafka UI and in the DLQ.

### Delivery guarantees

- **Producer:** `acks=all` and an idempotent producer, so broker-side retries never duplicate a message.
- **Consumer:** at-least-once. Auto-commit is off. The offset is committed **only after** the message was fully handled: processed, re-published to the retry topic, or dead-lettered.
- **Crash or shutdown mid-job:** no commit, so the message is redelivered. If publishing to the retry topic or the DLQ itself fails (Kafka down), the consumer `Seek`s back to the message and tries again after 5 s. If the partition was revoked meanwhile, the seek is skipped and the new owner redelivers the message.
- **Consumer errors:** a non-fatal `ConsumeException` (broker unavailable, leader moving) is logged, and consumption continues after 1 s; librdkafka reconnects by itself. A **fatal** Kafka error stops the process on purpose, and `restart: unless-stopped` brings up a fresh worker with a new consumer. A worker never silently stops consuming.

### Idempotency strategy

Duplicates are expected, so they are handled at two levels:

1. **Job level** (`CrawlJobProcessor`)
   - A job that is already terminal (Completed, Failed, Canceled) is **skipped**. This covers a duplicate after completion, and a cancel before pickup.
   - A `Running` job is **crawled again**. This covers a worker crash mid-crawl. `Start()` on a running job is a no-op and keeps the original `started_at`.
2. **Row level** (`PageStore.SavePageAsync`, one transaction)
   - The page is written with `INSERT … ON CONFLICT (job_id, url) DO UPDATE … RETURNING id`. The fetch result is refreshed, while depth and parent are kept (the first discovery wins).
   - The page's edges are **replaced**: delete, then a bulk insert with `ON CONFLICT DO NOTHING`.
   - Processing the same message twice therefore leaves exactly the same rows.

This was verified on the running stack by replaying the same Kafka message, both against a Completed job and against a job reset to Running: still 7 pages, 11 edges, and the same page ids. It is also covered by `Running_the_same_job_twice_produces_identical_rows` and by the Postgres tests in `PostgresStoreTests`.

Status changes use **optimistic concurrency** (`xmin`). If the API cancels while the worker completes, the second writer gets a conflict, re-reads the job and sees it is terminal. Cancel always wins.

### Retry policy: what counts as transient

| Failure | Classified as | Handling |
|---|---|---|
| Child page: timeout, network error, 408, 429, 5xx | transient, per request | Polly retries 2× in-process. If it still fails, the page is saved as `Failed` and the **crawl continues** |
| Child page: 4xx, or not HTML | permanent, per page | Saved as `Failed` / `SkippedNotHtml`, crawl continues |
| **Start page**: timeout, network error, 408, 429, 5xx (after Polly) | **transient, per job** | → `crawl-jobs-retry`: attempt 2 after **5 s**, attempt 3 after **10 s** (`base × 2^(attempt-1)`) |
| Database: `NpgsqlException.IsTransient`, EF `RetryLimitExceededException`, `TimeoutException`, non-fatal `KafkaException` | transient, per job | Same retry topic |
| Start page 4xx | permanent | Job `Failed` immediately, no retry |
| TLS handshake failure (untrusted, expired or mismatched certificate), any page | permanent | Not retried by Polly. Child page → `Failed` *"TLS certificate not trusted: …"*; start page → job `Failed` immediately |
| Job ran longer than 15 min | permanent | Job `Failed` |

`MaxJobAttempts` = 3. Classification is in `FailureClassifier`.

### DLQ handling: what gets routed there

- **Poison messages:** malformed JSON, an empty payload, an unsupported `schemaVersion`, a missing `jobId`, or an invalid `attempt`. These go to the DLQ immediately and are never retried.
- **Unknown job:** the message references a job id that is not in the database.
- **Retries exhausted:** the 3rd transient failure. The job is marked `Failed` with the reason (e.g. *"Gave up after 3 attempt(s): Start page … is unavailable"*).
- **Unexpected (non-transient) exceptions**, i.e. bugs: the job is marked `Failed`.

Each DLQ message is the original key and payload (byte-for-byte, even if unparseable), plus `dlq-reason`, `original-topic`, `original-partition` and `original-offset`. To **inspect** it, use Kafka UI (http://localhost:8085) or:

```bash
docker compose exec kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:9092 \
  --topic crawl-jobs-dlq --from-beginning --property print.headers=true --property print.key=true
```

To **replay**, fix the cause, then produce the payload back to `crawl-jobs`. Replays are safe because of the idempotency above, but a job already marked `Failed` is skipped; a replay tool would reset it to `Pending` first (see "Next").

### Cancellation

`POST /cancel` sets the status to `Canceled` (409 if the job is already finished). The worker polls the job status every 2 s during a crawl and stops between pages. Pages crawled before the stop are kept and shown as a partial result.

A very short crawl can finish before the first check. It then keeps its pages, but the status stays `Canceled`: the worker sees a terminal job and does not overwrite it.

---

## 7. Observability

- **Structured JSON logs** from both services (console JSON formatter with scopes).
  - API requests carry `CorrelationId`.
  - The worker scopes every log line of a message with `JobId`, `CorrelationId`, `Attempt` and `MessageId`, so a single job can be followed from the HTTP request to the last page.
  - Polly logs each HTTP retry.
- **Health endpoints** on both API and Worker:
  - `/health/live`: the process is up. Use it for restarts, so a database outage does not cause a restart loop.
  - `/health/ready` and `/health`: Postgres is reachable (EF check), and Kafka is reachable with the `crawl-jobs` topic present. A JSON body shows each check.
- **Kafka UI** to inspect topics, consumer-group lag, and DLQ contents.

---

## 8. Tests (152)

| Suite | What it covers |
|---|---|
| Unit: `UrlNormalizerTests` | Relative links (`../`, `./`, `//host`, `?q`), fragments, case, ports, user info, dot segments, rejected schemes, max length |
| Unit: `PageLinksTests` | The ratio: design example (2/3), zero links, only ignored links, all internal/external, subdomains are external, ratio depends on the starting host, several internal hosts after a redirect |
| Unit: `CrawlJobTests`, `PageTreeTests`, `HtmlLinkExtractorTests` | State machine and validation, tree building and ordering, `<a href>` only, `<base href>`, broken HTML |
| Unit: `MessageHandlingTests`, `HttpRetryPolicyTests`, `PageFetcherTests` | Poison message detection, retry message (`attempt`, `notBefore`), transient vs. permanent classification, retry topic vs. DLQ by attempt, HTTP retry predicate (5xx/429/408/network yes; 4xx and TLS no), a stalled response body times out |
| API: `JobEndpointsTests` (in-memory host) | 202 + Location + published message + correlation id, 400 per field, 503 marks the job Failed, 404, history paging and validation, cancel then 409, liveness |
| **Integration: `CrawlEngineTests` (local HTML fixtures)** | Real fetcher + parser + engine over `tests/…/Fixtures/example-site`: exact ratios, parents and edges; depth 0/1; page limit; each URL fetched once; **same job twice → identical rows**; PDF/404/503/TLS-error children; start page 404 or TLS error → Failed at once, 503 → retry; cancel; start page redirecting to `www.` (followed) or to another domain (not followed) |
| **Integration: `CrawlJobProcessorTests`** | The job lifecycle per delivered message: Pending → Completed; a duplicate of a completed job changes nothing; a redelivered Running job is re-crawled and keeps its start time; canceled before or during the crawl stays Canceled; start page 404 → Failed, 503 → transient (stays Running for the retry); unknown job → poison; DLQ marks Running jobs Failed but never touches finished ones |
| **Integration: `PostgresStoreTests` (Testcontainers)** | Real SQL: upsert idempotency, first discovery keeps the tree position, edges replaced, the same URL in two jobs, summary, progress never backwards, optimistic concurrency conflict, history order |

Verified manually on the running stack: the happy path, a duplicate Kafka message (Completed and Running), cancel and 409, validation, an unreachable start page → retry 5 s → 10 s → DLQ → Failed, a poison message → DLQ, and the health endpoints.

---

## 9. Assumptions

- **Starting domain = host of the submitted URL, plus its `www.` variant if the start page redirects there.**
  - Hosts match exactly otherwise: `blog.example.com` is external to `example.com`.
  - The redirect rule is an assumption beyond the spec. Many sites send `example.com` to `www.example.com`. Read literally, every link on such a site would be external and the crawl would stop after one page, which is clearly not what the user meant. The address the start page landed on also counts as the start page, so it is not crawled a second time. Only `example.com` and `www.example.com` are treated as one site: a redirect to any other host does not widen the crawl, so a redirecting URL cannot point the crawler at another (possibly internal) host.
  - Scheme and port are ignored for "internal", so `http://` and `https://` on the same host are both internal.
- **Links** are `<a href>` only (not `<link>`, `<script>` or `<img>`), counted once per distinct normalized URL. A self-link counts as a link.
- **Paths are case-sensitive and the trailing slash is significant:** `/a` and `/a/` are different URLs, as they can be different resources.
- **Every job is independent.** The same URL in two jobs is fetched and computed twice. A job is a snapshot in time, and the ratio depends on the job's starting host.
- **Tree:** a page appears once, under the parent that discovered it first. Every other link to it is an edge. Siblings are sorted by URL.
- **Progress** is `processed / discovered so far`. The total is unknown up front, so the percentage can go back down when a new level is discovered. A completed job is always 100%.
- **A non-HTML start page** gives a Completed job with one `SkippedNotHtml` page.

---

## 10. Known limitations

- **No outbox.** The API saves the job and *then* publishes it. If publishing fails, the job is marked `Failed` and the API returns 503. However, a crash *between* the two steps leaves a `Pending` job with no message. The fix is a transactional outbox table plus a relay, or a sweeper that re-publishes stale `Pending` jobs.
- **No robots.txt or per-host rate limiting.** Concurrency is capped at 4 per job, but several jobs against the same host are not coordinated.
- **Redirects can produce duplicate pages.** A page is stored under the URL that was requested, so `/a` and `/a/` are both crawled even when one redirects to the other. Only the start page's redirect target is recognized as the same page. The fix: also de-duplicate on the final URL of every fetch.
- **A re-crawl does not remove rows from an earlier attempt.** If a redelivered job finds fewer pages than the attempt that crashed (e.g. a page changed in between), the extra pages from the first attempt stay. That is rare and harmless for the counts shown, but not exact. The fix: delete the job's pages before a re-crawl, or mark rows with an attempt number.
- **Retry backoff pauses the whole worker.** The wait for `notBefore` (5 s, then 10 s with the defaults) runs inside the single consume loop. It is capped at 1 minute, so the wait plus the 15-minute job limit stays below Kafka's 20-minute `max.poll.interval`. For that time, the worker processes nothing at all, not even a new job on its `crawl-jobs` partition. Other workers are not affected. This is acceptable at this scale, because retries are rare and short.

  The fix is the same as for the rebalance issue below. Either `Pause()` the retry partition and keep polling `crawl-jobs`, or use a separate consumer for the retry topic. A delay-queue or scheduler would also work.
- **One job per worker at a time, and manual scaling.** Scale with `--scale worker=N`, up to the 3 partitions; more partitions allow more workers. There is no autoscaling (see "Next").
- **Rebalances wait for busy workers.** A job is processed inside the poll loop. When a worker joins or leaves, the rebalance waits until the busy workers finish their current job and poll again, at most `max.poll.interval.ms` (20 min). The fix: process on a background task, `Pause()` the partition, and keep polling.
- **Re-processing a Running job re-fetches pages** (correct, but wasteful). Resuming from the stored frontier would avoid it.
- **The tree is built in memory per request.** That is fine for ≤ 200 pages. For large jobs: load children per node via an index on `(job_id, parent_page_id)`, and cache completed trees.
- `COUNT(*)` for history totals and offset paging. Keyset paging on `(created_at, id)` would scale better, and the index already supports it.
- **Encodings:** HTML charsets other than those built into .NET fall back to UTF-8.
- **TLS-inspecting networks** (corporate proxies, filtering services). These re-sign HTTPS traffic with their own root CA. The host OS trusts that CA, but the Linux containers do not, so every HTTPS crawl fails with *"TLS certificate not trusted: … PartialChain"*. Crawl `http://demo-site/` or use a normal network. The fix would be to add the proxy's root CA to the worker image (`update-ca-certificates`).
- **No authentication or authorization.** Anyone who can reach the API can create, read and cancel any job. Production would put the API behind an identity provider, store an owner id on each job and filter every query by it.
- **No SSRF protection.** The worker fetches whatever the URL points to, including `localhost`, private IP ranges and cloud metadata addresses, and follows redirects without re-checking the target. The fix: a `SocketsHttpHandler.ConnectCallback` that resolves the host and refuses private, loopback and link-local addresses before connecting. It runs for every connection, including redirect hops, and closes DNS-rebinding tricks too. The demo site would need an explicit development allow-list.
- **Development credentials.** Postgres uses a fixed password from `docker-compose.yml`, and Kafka and Kafka UI have no authentication. Their host ports are bound to `127.0.0.1`, so they are reachable only from this machine. Production would use secrets and a least-privilege database role.
- **No data retention.** Jobs, pages and edges are kept forever; PostgreSQL has no row TTL. Deleting a job already removes its pages and edges (`ON DELETE CASCADE`), so a cleanup only has to delete old jobs. See "Next".
- **No frontend tests.**

---

## 11. Priorities: what I did first, what I cut, what's next

**Done first, and why:**
1. **Domain rules with unit tests:** URL normalization, the ratio, and the job state machine. Correctness carries the most weight (30%), and everything else depends on these rules being right.
2. **The SQL model with idempotent upserts.** Idempotency is required by the event-driven section and is easiest to get right in the database itself.
3. **API, then worker with retry topic and DLQ:** the core of the event-driven design.
4. **UI, fixture-based integration tests, Postgres tests, an end-to-end run, docs and CI.**

**Cut or simplified, and why:**
- **One message per page.** For jobs of at most 200 pages, the shared bookkeeping it needs (claims, limits, completion) costs more than it gains (see Architecture).
- **Outbox.** Replaced by compensation (mark the job Failed) plus documentation, given the time.
- **SignalR/SSE.** Polling is enough and more robust.
- **robots.txt, rate limiting, auth, SSRF guard.** Important for production, not for demonstrating the design.
- **Frontend tests.** Backend behaviour has more weight, and the UI is thin.

**Next, with more time (most important first):**

1. **Reliability.**
   - A transactional outbox, plus a sweeper that re-publishes stale `Pending` jobs and recovers stuck `Running` ones.
   - A DLQ replay tool: reset the job to `Pending` and re-publish.
   - Resume a redelivered job from its stored frontier instead of re-crawling it.
2. **Security and politeness.**
   - An SSRF guard that checks the resolved IP on every connection, including redirects (see Known limitations).
   - Authentication, with jobs owned by a user.
   - robots.txt and a per-host rate limit shared across jobs.
3. **Scale.**
   - Autoscale workers on consumer lag (details below).
   - A shared page cache across jobs (e.g. Redis), keyed by normalized URL with a short TTL (e.g. 10 minutes). It stores the HTTP status, final URL and extracted links, so jobs crawling the same popular pages at the same time do not fetch them again. The ratio is still computed per job, because it depends on the job's starting host. Trade-off: a job may see a page up to one TTL old, against the "every job is a fresh snapshot" assumption; the short TTL keeps that window small.
   - Load the tree's children per node, keyset pagination for history, and cache completed trees.
4. **Operations.**
   - Metrics and tracing with OpenTelemetry: pages/s, fetch latency, retries, consumer lag, DLQ count.
   - Retention: a daily task deletes jobs that finished more than N days ago (e.g. 30), in small batches; the cascade removes their pages and edges. At larger scale, partition `pages` and `page_edges` by month and drop old partitions.
5. **UI.** Server-sent events (SSE) for live progress instead of polling, and frontend tests (Vitest + React Testing Library).

### Autoscaling workers on lag: 1 when quiet, 3 when busy

Docker Compose cannot autoscale, so this belongs to the deployment platform. On Kubernetes, use a [KEDA](https://keda.sh) `ScaledObject` with the Kafka scaler:

```yaml
apiVersion: keda.sh/v1alpha1
kind: ScaledObject
metadata: { name: crawl-worker }
spec:
  scaleTargetRef: { name: crawl-worker }   # the worker Deployment
  minReplicaCount: 1                      # quiet: one worker
  maxReplicaCount: 3                      # = partitions of crawl-jobs; more would idle
  cooldownPeriod: 300                     # scale down only after 5 quiet minutes
  triggers:
    - type: kafka
      metadata:
        bootstrapServers: kafka:9092
        consumerGroup: crawl-worker
        topic: crawl-jobs
        lagThreshold: "2"                 # target lag per replica; a message = a whole job (minutes), so keep it low
        offsetResetPolicy: earliest
```

Why it is safe:
- Scale-down sends SIGTERM. The worker closes its consumer, and the uncommitted in-flight job is redelivered and re-crawled idempotently.
- `terminationGracePeriodSeconds` should cover a typical job, so most jobs finish instead of restarting.

To go beyond 3 workers, add partitions first. Combine this with processing on a background task (see "Rebalances wait for busy workers" in Known limitations), so that scaling does not wait for busy workers.

Without Kubernetes, a small "autoscaler" service could read the lag through the Kafka Admin API and call `docker compose up --scale`. That needs the Docker socket mounted, which I would not ship.
