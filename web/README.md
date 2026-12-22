# Crawler web UI

React 18 + TypeScript + Vite. Three screens: **Start Crawl**, **Job Details** (status, progress by polling, page tree) and **History**.

See the [main README](../README.md) for the whole system.

## Run

With Docker, the UI is part of `docker compose up` and served by nginx at http://localhost:3000, which also proxies `/api` to the Crawl API.

For development against an API running on port 5000:

```bash
npm ci
npm run dev     # http://localhost:5173, /api is proxied to http://localhost:5000
npm run lint
npm run build
```

## Layout

| Folder | Contents |
|---|---|
| `src/api` | Typed API client and response types |
| `src/hooks/usePolling.ts` | Polls a request until a condition is met; aborts on unmount |
| `src/components` | Loading/error states, progress bar, status badge, page tree |
| `src/pages` | The three screens |
