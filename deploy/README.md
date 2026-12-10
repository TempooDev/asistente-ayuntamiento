# Deployment options

Three ways to run the assistant. All use the same images, variables and services; pick the one that fits the host.

| Option | Files | When |
|---|---|---|
| Dokploy (current production) | `docker-compose.yml` at the repository root, `docs/deploy-dokploy.md` | A VPS with Dokploy, images from GHCR, PostgreSQL managed by Dokploy, documents in Cloudflare R2 |
| Standalone Docker Compose | `deploy/compose/` | One server (a municipal server or an EU cloud VM) with only Docker: everything runs on it, images are built from source |
| Kubernetes (Kustomize) | `deploy/k8s/` | A cluster; object storage is external (R2, S3, MinIO) |
| Kubernetes (Helm) | `deploy/helm/asistente-ayuntamiento/` | The same stack as a chart with values: image tags, external data services, existing Secret, Ingress, network policies |

## Standalone Docker Compose

Requirements: Docker with Compose v2, 4 vCPU and 16 GB RAM for the services and small local models (more, or a GPU, for
larger chat models), outbound HTTPS to `boe.es` and `juntadeandalucia.es` for the daily bulletins, and an OpenID Connect provider (an Auth0 tenant, the municipality's own provider or the sample Keycloak of the compose, see [docs/oidc.md](../docs/oidc.md)).

```bash
cp deploy/compose/.env.example deploy/compose/.env    # fill in the required values
docker compose -f deploy/compose/docker-compose.standalone.yml --env-file deploy/compose/.env up -d --build
```

- The UI and the API are served on `http://<host>:${GATEWAY_PUBLISHED_PORT}` (8080 by default). Put a TLS reverse
  proxy in front of it.
- `COMPOSE_PROFILES=local-models` runs Ollama in the compose and pulls the configured models: no query leaves the server.
  Without it, set `AI_CHAT_PROVIDER`/`AI_EMBEDDINGS_PROVIDER` (`google`, `openai`, `openrouter`) and their keys, or point
  `OLLAMA_ENDPOINT` to an Ollama server on the private network.
- `COMPOSE_PROFILES=keycloak` (comma-separated with `local-models`) also starts a Keycloak with a sample realm to try OpenID Connect without Auth0; the UI still signs in with Auth0 only.
- The ApiService applies the database migrations and creates the bucket on startup.
- `CHAT_RETENTION_DAYS` deletes inactive chat history after that many days (0 keeps it).

## Kubernetes

```bash
cp deploy/k8s/secret.example.yaml secret.yaml        # fill in, never commit it
kubectl create namespace asistente-ayuntamiento
kubectl apply -n asistente-ayuntamiento -f secret.yaml
kubectl apply -k deploy/k8s
```

Edit `configmap.yaml` (models, bulletins, retention, query rate limit), the Ingress host and TLS secret, and the image tags in
`kustomization.yaml` (pin a `sha-xxxxxxx` tag published by CI instead of `latest`).
The manifests mirror the compose files: single replicas, StatefulSets with volumes for PostgreSQL, Qdrant and
RabbitMQ, and external object storage.

CI checks that they render and are valid Kubernetes (`kubectl kustomize | kubeconform`); they have not been run
against a live cluster yet. What they set for security:

- Every application pod runs as non-root with no privilege escalation, no Linux capabilities, the runtime default
  seccomp profile and no ServiceAccount token. The Go scraper also has a read-only root filesystem; the .NET images
  keep a writable one because the runtime writes to `/tmp`.
- Memory requests equal limits; there is no CPU limit on purpose (it throttles the .NET thread pool).
- `network-policies.yaml` closes the namespace to ingress traffic and opens only the paths the services use. Egress is
  open (model providers, Auth0, object storage and the bulletin sites). It needs a CNI that enforces NetworkPolicy.
- The Ingress terminates TLS (`asistente-tls` secret, for example issued by cert-manager) and limits the request body.
  The Gateway adds `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` and, for
  HTTPS requests, `Strict-Transport-Security`. It sets no `Content-Security-Policy` yet: that needs a policy tested
  against the real UI build (Auth0, Faro).
- `POST /api/v1/query` allows 30 requests per minute and user (`RateLimit__Query__PermitsPerMinute`, 0 = no limit) and
  answers 429 beyond that.

## Helm

```bash
helm install asistente deploy/helm/asistente-ayuntamiento -n asistente-ayuntamiento --create-namespace   -f my-values.yaml
```

`my-values.yaml` (keep it out of git) must give the four generated secrets (`secrets.postgres.password`,
`secrets.rabbitmqPassword`, `secrets.qdrantApiKey`, `secrets.internalGrpcKey`; `openssl rand -hex 32`), the
object storage (`secrets.blob.*`), Auth0 (`secrets.auth0.*`), the model keys (`secrets.ai.*`), `ingress.host` and
`global.imageTag`. Or create the Secret yourself and set `secrets.existingSecret` (it needs every key of
`templates/secret.yaml`). Set `postgres.enabled`, `qdrant.enabled` or `rabbitmq.enabled` to `false` and
`<service>.host` to use an external instance. The chart renders the same objects as `deploy/k8s`; CI lints it and
validates what it renders.

## Building the images

Each .NET service has a Dockerfile (build context = repository root); the scraper builds from `src/go-scraper`:

```bash
docker build -f src/AsistenteAyuntamiento.ApiService/Dockerfile -t asistente/apiservice .
docker build -f src/AsistenteAyuntamiento.Worker/Dockerfile -t asistente/worker .
docker build -f src/AsistenteAyuntamiento.Gateway/Dockerfile -t asistente/gateway .   # includes the Angular UI
docker build -t asistente/go-scraper src/go-scraper
```

CI builds the four images on every push, checks that they run as non-root and scans them with Trivy (it fails on
CRITICAL vulnerabilities that already have a fix). Dependabot proposes updates of the NuGet, npm and Go dependencies,
the base images and the GitHub Actions every week.

CI publishes the same services to GHCR with `dotnet publish -t:PublishContainer` (`.github/workflows/deploy.yml`).
