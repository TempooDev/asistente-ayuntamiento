# Arquitectura

**AsistenteAyuntamiento** es un asistente RAG para personal municipal sobre boletines oficiales (BOE, BOJA). En desarrollo lo orquesta **.NET Aspire**; en producción se despliega con Docker Compose (Dokploy).

```mermaid
graph TD
    SPA[Angular SPA] -->|HTTPS| GW[Gateway YARP]
    GW -->|/api, /hubs| API[ApiService]
    API -->|EF Core| PG[(PostgreSQL)]
    API -->|búsqueda| QD[(Qdrant)]
    API -->|LLM por tenant| LLM[Ollama / OpenAI / OpenRouter / Gemini]
    API -->|encola| MQ[RabbitMQ]
    API <-->|gRPC + x-internal-key| GO[Scraper Go]
    GO -->|JSON + originales| S3[(S3: RustFS / R2)]
    GO -->|documents_to_process_*| MQ
    MQ --> WB[Worker BASELINE]
    MQ --> WH[Worker HIERARCHICAL]
    MQ --> WR[Worker RECURSIVE]
    MQ --> WS[Worker SEMANTIC]
    WB & WH & WR & WS -->|lee| S3
    WB & WH & WR & WS -->|chunks, fragmentos| PG
    WB & WH & WR & WS -->|vectores| QD
    WB & WH & WR & WS -->|estado| MQ
    MQ -->|document_notifications_exchange| API
    API -->|SignalR| SPA
```

## Proyectos

| Proyecto | Responsabilidad |
|---|---|
| `AsistenteAyuntamiento.AppHost` | Orquestación Aspire: Postgres (pgvector/pg16), RabbitMQ, Qdrant, RustFS, Ollama, Angular y el scraper Go. |
| `AsistenteAyuntamiento.Gateway` | YARP: sirve la SPA y enruta `/api` y `/hubs` a la API. |
| `AsistenteAyuntamiento.ApiService` | Endpoints minimal API, hubs SignalR (`/hubs/chat`, `/hubs/notifications`) y gRPC. Solo traduce transporte a servicios de Application. |
| `AsistenteAyuntamiento.Worker` | Consumidores de ingesta en modo `BASELINE`, `HIERARCHICAL`, `RECURSIVE` o `SEMANTIC` (`WORKER_PIPELINE_MODE`). Las variantes de estudio solo arrancan en producción con el perfil `chunking-study`. |
| `AsistenteAyuntamiento.Evaluation` | Evaluación offline: hace las preguntas fijas a cada variante, puntúa con RAGAS (`eval/ragas`), importa los resultados y genera el informe de latencia operativa (`eval/README.md`). |
| `AsistenteAyuntamiento.Application` | Casos de uso, puertos y orquestación de IA. Sin SDKs de infraestructura. |
| `AsistenteAyuntamiento.Domain` | Entidades y enums. Sin paquetes. |
| `AsistenteAyuntamiento.Infrastructure` | Implementación de los puertos (EF Core, Qdrant, S3, RabbitMQ, Semantic Kernel). |
| `AsistenteAyuntamiento.ServiceDefaults` | OpenTelemetry, health checks y service discovery. |
| `src/AsistenteAyuntamiento.Angular` | SPA (`core/`, `shared/`, `features/`), señales y `OnPush`. |
| `src/go-scraper` | Scraper de BOE y BOJA (`cmd/scraper`). Ver `docs/go-scraper-integration.md`. |

## Capas y puertos (.NET)

`Domain ← Application ← Infrastructure ← hosts (ApiService, Worker)`. `tests/AsistenteAyuntamiento.ArchitectureTests` lo comprueba en CI: Domain no usa paquetes, Application no usa Qdrant, AWS, RabbitMQ, Npgsql ni conectores de proveedor, `IgnoreQueryFilters` solo en ficheros permitidos, y los endpoints no tocan EF Core.

| Puerto (Application) | Implementación (Infrastructure) |
|---|---|
| `IAppDbContext` (+ `ExecuteInTransactionAsync`) | `AppDbContext` (EF Core, Npgsql) |
| `IVectorStore` | `QdrantVectorStore` (colecciones `document_chunks`, `document_chunks_recursive`, `document_chunks_semantic` y `child_fragments`, creadas en la primera escritura) |
| `IBlobStorage` | `S3BlobStorage` (RustFS / Cloudflare R2) |
| `IFullTextSearch` | `PostgresFullTextSearch` (`tsvector` de los fragmentos) |
| `IIngestionMaintenance` | `IngestionMaintenance` (reset de la ingesta baseline: borra sus fragmentos y estados sin tocar las otras variantes) |
| `IIngestionQueuePublisher` | `RabbitMqIngestionPublisher` (persistente + publisher confirms) |
| `IChatModelFactory` | `ChatModelFactory` (clientes HTTP con nombre, fallback con credenciales propias) |
| `IBackgroundWorkQueue` | `BackgroundWorkQueue` + `BackgroundWorkProcessor` (trabajo en segundo plano con tenant, cancelado al apagar) |

Registro: `AddApplicationServices()` (Application) y `AddInfrastructureServices()` (Infrastructure); los hosts solo añaden lo propio (SignalR, gRPC, consumidores).

## Chat y Arena

`AiChatService` es una fachada sobre:

- `IRagPipeline`: `FlatChunkRagPipeline`, una por variante plana (tamaño fijo, recursiva y semántica: búsqueda densa en su colección), y `HierarchicalRagPipeline` (expansión de consulta, búsqueda híbrida RRF densa + texto completo, generación en lenguaje claro). Todas exponen `RunForEvaluationAsync` para la evaluación offline.
- `ChatStreamingService`: modelo del tenant con fallback ante cuota (429), errores tipados (`LLM_*`).
- `IAiCallRecorder`: `AiCallLog` y métricas.
- `WinningPipelineSelector`: responde la variante de `Rag:ProductionPipeline` o, si no se configura, la pipeline con más victorias en Arena (agregado en SQL, caché de 5 min).
- `ShadowTestScheduler`: una muestra de respuestas ejecuta también la otra pipeline en segundo plano y guarda la batalla.
- `ArenaStreamingService`: ambas pipelines en paralelo, reenviadas según llegan.

Los prompts están en `Common/Prompts/PromptCatalog`.

## Multi-tenancy y seguridad

- Tenant = organización de Auth0 (`org_id`). Sin tenant, la API responde 403 fuera de Development.
- Filtros de consulta de EF por tenant; los documentos y vectores de boletines son globales.
- Dos ámbitos de administración (los guards de Angular son solo UX):
  - **plataforma** (`admin-plataforma`, `Policies.PlatformAdmin`): ingesta, scraper, métricas en memoria de todos los tenants y analíticas de Arena;
  - **organización** (`admin-organizacion`, `Policies.OrganizationAdmin`): configuración de IA, resumen e historial de uso del tenant y comparación de Arena;
- Claves de IA por tenant cifradas con Data Protection y de solo escritura.
- gRPC API ↔ scraper autenticado con `x-internal-key` en ambos sentidos.
- Errores al cliente con códigos estables, sin detalles de excepción.

## Datos personales, avisos y retención

El marco normativo (Reglamento de IA, RGPD, ENS, reutilización de los boletines) está en el capítulo de requisitos de la memoria y en el cambio `legal-compliance-notices`. En el sistema se concreta así:

- **Avisos.** El chat muestra siempre que es un asistente de IA, que sus respuestas son informativas y no oficiales, que no deben escribirse datos personales y cuántos días se conservan las conversaciones. Cada respuesta con fuentes termina con la atribución del BOE o del BOJA (`SourceCitations`).
- **Retención.** `ChatRetentionWorker` (API) borra, al arrancar y cada hora, las conversaciones cuyo último mensaje tiene más de `Chat:RetentionDays` días (15 por defecto; 0 lo desactiva), con sus mensajes, y las copias de mensajes fallidos de más de ese tiempo. Solo registra recuentos. Las batallas de Arena no se borran: guardan la pregunta y las dos respuestas, incluida una muestra del 40 % del chat ordinario (`ShadowTestScheduler`), y el aviso del chat lo advierte. El mismo proceso les quita el usuario (`UserId` pasa a `anonymous`) al votar, o a los `Chat:RetentionDays` días si no se vota.
- **Proveedores de modelos.** En producción, modelos de código abierto alojados por la propia organización o proveedores que se comprometan por contrato a no usar el contenido para entrenar. Es una política de despliegue, no una restricción del código: la configuración por tenant permite otros proveedores (véase `deploy-dokploy.md`).
- **Destinatarios.** Personal administrativo de ayuntamientos y organismos públicos, no la ciudadanía; los prompts les hablan de usted.

## Mensajería

Contrato completo en `docs/messaging-contract.md`:

- Colas de trabajo `documents_to_process_baseline` y `documents_to_process_hierarchical`, cada una con `.retry` (30 s) y `.dlq`. Mensajes persistentes, publisher confirms y reintentos acotados en `RabbitMqConsumerBase<T>`.
- Ingesta idempotente: Postgres primero y después se reemplazan los vectores del documento. Un fallo en Qdrant deja el estado `VectorSyncFailed`.
- Estado de documentos: `document_notifications_exchange` (fanout) → API → SignalR (grupo `role:platform-admin`).

## Frontend (Angular)

```
src/app/
  core/      auth (AuthFacade, guards, AUTH_RUNTIME_CONFIG), realtime (HubConnectionFactory, notificaciones), layout (tema)
  shared/    markdown (servicio + pipe), ui (toasts, diálogo de confirmación, foco), models
  features/  chat, documents, settings, profile, arena, analytics, auth-pages
             cada una con data-access/, models/ y componentes
```

Rutas con `loadComponent`. El chat guarda su estado en `ChatStore` (señales inmutables; el streaming se vuelca una vez por frame).

## Calidad y entrega

- CI (`.github/workflows/ci.yml`):
  - higiene: ficheros > 5 MB;
  - .NET: `dotnet format`, build y tests, incluidos Testcontainers para RabbitMQ y Postgres;
  - Angular: tests y build;
  - Go: `vet`, `gofmt` y tests con `-race`;
  - protos: regeneración sin cambios.
- `main` exige esos cinco checks.
- Deploy (`deploy.yml`): tras CI en verde sobre `main`, construye las imágenes afectadas con tags `sha-<short>` y `latest`, y avisa a Dokploy (entorno `production`, con aprobación).
- Versiones centralizadas en `Directory.Packages.props`. Los warnings de nullable son errores.
