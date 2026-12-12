# Go Scraper & Ingestion Integration Design

This document details the architecture, design, and data contracts for integrating the Go-based Scraper service into the DemoTfg RAG system, leveraging Cosmtrek Air for hot-reloading in the .NET Aspire developer environment.

---

## 1. System Architecture Diagram

The Go Scraper runs as an independent worker alongside the .NET core application, orchestrated by .NET Aspire.

```mermaid
graph TD
    %% Scraper Components
    Sources[Official Gazettes: BOE, BOJA] -->|Fetch| GoScraper[Go Scraper Service]
    GoScraper -->|Upload JSON + original| Storage[S3-compatible storage]
    GoScraper -->|Publish Ingest Event| RabbitMQ[RabbitMQ Message Broker]

    %% Ingestion / Processing Components
    RabbitMQ -->|Consume Event| dotnetWorker[C# Semantic Kernel Worker]
    Storage -->|Read JSON| dotnetWorker
    dotnetWorker -->|Request Embeddings / LLM| Ollama[Ollama Server]
    dotnetWorker -->|Store Vectors| Postgres[(PostgreSQL + pgvector)]
    
    %% API and Frontend
    Web[Angular SPA] -->|HTTP / API| API[API Service]
    API -->|Read/Write Data| Postgres
```

---

## 2. Go Scraper Service Overview

The scraper is a single Go binary (`cmd/scraper`, wiring only) built from these packages:

| Package | Role |
|---|---|
| `internal/config` | Loads and validates every environment variable; reports all problems at once. |
| `internal/httpx` | Shared HTTP client: per-site rate limit, timeout, retries with exponential backoff and jitter that stop when the context is cancelled. |
| `internal/provider/{boe,boja}` | Stateless bulletin providers: `FetchSummary(ctx, date, Options)` and `FetchDocument(ctx, ref)`. BOE and BOJA are the only bulletins in scope. |
| `internal/pipeline` | `Orchestrator`: one job at a time (schedule, HTTP and gRPC share the lock), filter rules (fail closed), storage, queueing, metrics and spans. |
| `internal/storage` | S3-compatible bucket with explicit credentials: `json/<source>/<id>.json` and the original as `raw-<ext>/<source>/<id>.<ext>`. |
| `internal/messaging` | Persistent publishing with confirms to both ingestion queues (`docs/messaging-contract.md`). |
| `internal/commandserver` | gRPC `ScraperCommandService.ForceScrape` for the .NET API; requires `x-internal-key`. |
| `internal/httpapi` | `GET /health`, `GET|POST /api/scrape?start=&end=&provider=&section=` (202 + job), `GET /api/jobs/{id}`. |
| `internal/logging` | JSON `slog` with `trace_id`/`span_id` from the active span. |

The daily schedule scrapes the previous day at `SCRAPE_SCHEDULE_HOUR` for `SCRAPE_SCHEDULED_PROVIDERS`. SIGINT/SIGTERM stop the servers gracefully, cancel the running job between documents and flush telemetry.

---

## 3. RabbitMQ Ingestion Event Contract

For every document the scraper stores, it publishes a persistent message to the ingestion queues. The queues, the message body (`source`, `document_id`, `blob_path`, `pipelines`), the headers and the retry and dead-letter queues are defined in [`messaging-contract.md`](messaging-contract.md), which is the source of truth. The blob it points to (`json/<SOURCE>/<id>.json`) and the original document (`raw-<ext>/<SOURCE>/<id>.<ext>`) live in the S3-compatible bucket; how each bulletin is read is described in [`boe_scraper_specification.md`](boe_scraper_specification.md).

---

## 4. Aspire Integration & Environment Configuration

Aspire runs the module with `AddGoApp("go-scraper", "../go-scraper", "./cmd/scraper")`; Docker builds the same package (`src/go-scraper/Dockerfile`). For hot reload outside Aspire, `air` uses `.air.toml` (sends SIGINT so shutdown runs).

### Environment variables

| Variable | Required | Default | Meaning |
|---|---|---|---|
| `Blob__Endpoint`, `Blob__AccessKeyId`, `Blob__SecretAccessKey` | yes | | S3-compatible bucket (RustFS, Cloudflare R2). |
| `Blob__BucketName` | no | `boletines` | Bucket name. |
| `ConnectionStrings__messaging` | no | | RabbitMQ; without it documents are stored but not queued. |
| `DOTNET_API_GRPC_URL` | no | `http://localhost:5001` | .NET API gRPC endpoint for the filter rules (`https://` uses TLS). |
| `INTERNAL_GRPC_KEY` | in production | | Shared key for gRPC calls in both directions (`Internal__GrpcApiKey` in the API). |
| `PORT`, `GRPC_PORT` | no | `8080`, `50051` | HTTP and gRPC ports. |
| `BOJA_FEEDS` | no | sections s51–s55 | Comma-separated Atom feeds; `BojaFeed` filter rules take precedence. |
| `SCRAPE_SCHEDULE_HOUR` | no | `1` | Local hour of the daily run. |
| `SCRAPE_SCHEDULED_PROVIDERS` | no | `BOE` | Providers of the daily run. |
| `SCRAPE_MAX_RANGE_DAYS` | no | `31` | Longest manual range. |
| `LOG_LEVEL` | no | `info` | `debug`, `info`, `warn` or `error`. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | no | | Enables traces and metrics export. |

Filter rules of type `Section` (BOE) and `BojaFeed` (BOJA) configure what is fetched; `Keyword` and `Department` rules filter documents. Sections passed in a request override the `Section` rules.
