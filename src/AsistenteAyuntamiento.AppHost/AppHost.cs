using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

var builder = DistributedApplication.CreateBuilder(args);

// ── Identity provider ─────────────────────────────────────────────────────────
// Local runs use a Keycloak container (the realm of deploy/compose/keycloak plus three development users), so signing
// in needs no external account. Publishing, or Auth:UseAuth0=true locally, uses an Auth0 tenant instead; its values are
// stored in user-secrets on AppHost (dev) or an external secrets store (prod):
// dotnet user-secrets set "Auth:UseAuth0" "true"                 --project src/AsistenteAyuntamiento.AppHost
// dotnet user-secrets set "Parameters:auth0-domain"         "..." --project src/AsistenteAyuntamiento.AppHost
// dotnet user-secrets set "Parameters:auth0-client-id"      "..." --project src/AsistenteAyuntamiento.AppHost
// dotnet user-secrets set "Parameters:auth0-client-secret"  "..." --project src/AsistenteAyuntamiento.AppHost
// dotnet user-secrets set "Parameters:auth0-audience"       "..." --project src/AsistenteAyuntamiento.AppHost
var useAuth0 = !builder.ExecutionContext.IsRunMode || string.Equals(builder.Configuration["Auth:UseAuth0"], "true", StringComparison.OrdinalIgnoreCase);

IResourceBuilder<KeycloakResource>? keycloak = null;
IResourceBuilder<ParameterResource>? auth0Domain = null, auth0ClientId = null, auth0ClientSecret = null, auth0Audience = null;
if (useAuth0)
{
    auth0Domain = builder.AddParameter("auth0-domain", secret: false);
    auth0ClientId = builder.AddParameter("auth0-client-id", secret: false);
    auth0ClientSecret = builder.AddParameter("auth0-client-secret", secret: true);
    auth0Audience = builder.AddParameter("auth0-audience", secret: false);
}
else
{
    // Password of the development users, generated once and kept in user-secrets; the realm import reads it from the
    // environment (${KEYCLOAK_DEV_PASSWORD}). The realm is imported on every start (no data volume), so the users are
    // always there and nothing else persists.
    var keycloakDevPassword = builder.AddParameter("keycloak-dev-password", new GenerateParameterDefault { MinLength = 16, Special = false }, secret: true, persist: true);
    // Plain HTTP on localhost: the API and the browser reach the same address, with no development certificate to trust.
#pragma warning disable ASPIRECERTIFICATES001 // evaluation API
    keycloak = builder.AddKeycloak("keycloak", port: 8081)
        .WithImageTag("26.8.2")
        .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
        .WithEnvironment("KEYCLOAK_DEV_PASSWORD", keycloakDevPassword)
        .WithRealmImport(WriteDevelopmentRealm(builder.AppHostDirectory));
}

// ── AI configuration ─────────────────────────────────────────────────────────
// Local runs use the Ollama container (llama3.2 + qwen3-embedding:0.6b) so development spends no provider tokens.
// To use the cloud provider from the ai-* parameters (user-secrets) locally:
// dotnet user-secrets set "Ai:UseCloud" "true" --project src/AsistenteAyuntamiento.AppHost
// Publishing always uses the parameters.
var useCloudAi = !builder.ExecutionContext.IsRunMode || string.Equals(builder.Configuration["Ai:UseCloud"], "true", StringComparison.OrdinalIgnoreCase);

void WithAi(IResourceBuilder<IResourceWithEnvironment> resource)
{
    if (!useCloudAi)
    {
        resource.WithEnvironment("Ai__Chat__Provider", "ollama")
                .WithEnvironment("Ai__Chat__Model", "llama3.2")
                .WithEnvironment("Ai__Embeddings__Provider", "ollama")
                .WithEnvironment("Ai__Embeddings__Model", "qwen3-embedding:0.6b")
                // Qwen3-Embedding ranks better with a task instruction on the query side (PromptCatalog.EmbeddingQueryInstruction).
                .WithEnvironment("Ai__Embeddings__UseQueryInstruction", "true");
        return;
    }

    resource.WithEnvironment("Ai__Chat__Provider", AiParameter("ai-chat-provider", secret: false))
            .WithEnvironment("Ai__Chat__Model", AiParameter("ai-chat-model", secret: false))
            .WithEnvironment("Ai__Chat__ApiKey", AiParameter("ai-chat-api-key", secret: true))
            .WithEnvironment("Ai__Embeddings__Provider", AiParameter("ai-embeddings-provider", secret: false))
            .WithEnvironment("Ai__Embeddings__Model", AiParameter("ai-embeddings-model", secret: false))
            .WithEnvironment("Ai__Embeddings__ApiKey", AiParameter("ai-embeddings-api-key", secret: true));
}

// Declared only when used, so a local Ollama run does not ask for them.
var aiParameters = new Dictionary<string, IResourceBuilder<ParameterResource>>();
IResourceBuilder<ParameterResource> AiParameter(string name, bool secret)
{
    if (!aiParameters.TryGetValue(name, out var parameter))
    {
        parameter = builder.AddParameter(name, secret: secret);
        aiParameters[name] = parameter;
    }
    return parameter;
}

// ── Cloudflare R2 secrets (Optional) ────────────────────────────────────────
// To use R2, set these in user-secrets or appsettings.json instead of parameters.
// If missing, the local RustFS container below is used.
var blobEndpoint = builder.Configuration["Blob:Endpoint"];
var blobAccessKeyId = builder.Configuration["Blob:AccessKeyId"];
var blobSecretAccessKey = builder.Configuration["Blob:SecretAccessKey"];
var blobBucketName = builder.Configuration["Blob:BucketName"] ?? AsistenteAyuntamiento.Shared.AppConstants.BlobStorage.DefaultBucketName;

// ── Local secrets generated by Aspire (persisted in user-secrets, never hardcoded) ─────
var minioUser = builder.AddParameter("minio-root-user", new GenerateParameterDefault { MinLength = 12, Special = false, Upper = false }, persist: true);
var minioPassword = builder.AddParameter("minio-root-password", new GenerateParameterDefault { MinLength = 24, Special = false }, secret: true, persist: true);
// Shared secret the Go scraper sends to the API's internal gRPC FilterConfigService.
var internalGrpcKey = builder.AddParameter("internal-grpc-key", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);

// Local S3-compatible object storage: RustFS (the minio/minio image is no longer pulled from Docker Hub).
// The minio-* parameters keep their names so existing user-secrets still apply.
var minio = builder.AddContainer("rustfs", "rustfs/rustfs")
    .WithVolume("rustfs-data", "/data")
    .WithHttpEndpoint(port: 9000, targetPort: 9000, name: "api")
    .WithHttpEndpoint(port: 9001, targetPort: 9001, name: "console")
    .WithEnvironment("RUSTFS_ACCESS_KEY", minioUser)
    .WithEnvironment("RUSTFS_SECRET_KEY", minioPassword)
    .WithEnvironment("RUSTFS_CONSOLE_ENABLE", "true");

var minioEndpoint = minio.GetEndpoint("api");

// No init container: the ApiService creates the bucket on startup (IBlobStorage.EnsureContainerAsync), and the
// scraper, the only writer, waits for the ApiService.

// Blob credentials: R2 values from configuration when set, otherwise the local RustFS ones.
void WithBlobStorage(IResourceBuilder<IResourceWithEnvironment> resource)
{
    resource.WithEnvironment("Blob__BucketName", blobBucketName);

    if (!string.IsNullOrEmpty(blobEndpoint))
    {
        resource.WithEnvironment("Blob__Endpoint", blobEndpoint)
                .WithEnvironment("Blob__AccessKeyId", blobAccessKeyId)
                .WithEnvironment("Blob__SecretAccessKey", blobSecretAccessKey);
    }
    else
    {
        resource.WithEnvironment("Blob__Endpoint", minioEndpoint)
                .WithEnvironment("Blob__AccessKeyId", minioUser)
                .WithEnvironment("Blob__SecretAccessKey", minioPassword);
    }
}

var postgresServer = builder.AddPostgres("postgres", port: 5432)
    .WithImage("pgvector/pgvector")
    .WithImageTag("pg16")
    .WithDataVolume("asistente-ayuntamiento-pgdata-v2")
    .WithLifetime(ContainerLifetime.Persistent);

var db = postgresServer.AddDatabase("asistente-ayuntamiento-db");

var rabbitmq = builder.AddRabbitMQ("messaging")
    .WithDataVolume("asistente-ayuntamiento-rmqdata")
    .WithLifetime(ContainerLifetime.Persistent);

var qdrant = builder.AddQdrant("qdrant")
    .WithDataVolume("asistente-ayuntamiento-qdrantdata")
    .WithLifetime(ContainerLifetime.Persistent);

// The models run in an Ollama container by default. On a Mac the container gets neither the GPU nor enough memory for
// the 7B evaluation model, so the native Ollama (Metal) can be used instead; its models are pulled by hand
// (ollama pull llama3.2 qwen3-embedding:0.6b qwen2.5:7b-instruct-q4_K_M) and it should run with
// OLLAMA_CONTEXT_LENGTH=16384 like the container:
// dotnet user-secrets set "ConnectionStrings:ollama" "Endpoint=http://localhost:11434" --project src/AsistenteAyuntamiento.AppHost
IResourceBuilder<IResourceWithConnectionString> ollama;
IResourceBuilder<IResource>? evaluationModel = null;
if (!string.IsNullOrEmpty(builder.Configuration["ConnectionStrings:ollama"]))
{
    ollama = builder.AddConnectionString("ollama");
}
else
{
    var ollamaContainer = builder.AddOllama("ollama")
        .WithDataVolume()
        // Ollama's default 4,096-token window drops a system prompt that does not fit (documents included) without
        // an error; the hierarchical answer sends up to ~6,500 tokens of legal text (Ai:Hierarchical:MaxContextChars).
        .WithEnvironment("OLLAMA_CONTEXT_LENGTH", "16384");
    // On CPU, local ingestion calls time out. With an NVIDIA GPU visible to the container runtime (Docker, or Podman
    // with the NVIDIA Container Toolkit and its CDI spec):
    // dotnet user-secrets set "Ollama:Gpu" "true" --project src/AsistenteAyuntamiento.AppHost
    if (string.Equals(builder.Configuration["Ollama:Gpu"], "true", StringComparison.OrdinalIgnoreCase))
    {
        ollamaContainer.WithGPUSupport();
    }
    ollamaContainer.AddModel("llama3.2");
    ollamaContainer.AddModel("qwen3-embedding:0.6b");
    // The evaluation's model (Evaluation:ChatModel), pulled into the volume the first time.
    evaluationModel = ollamaContainer.AddModel("qwen2.5:7b-instruct-q4_K_M");
    ollama = ollamaContainer;
}

var apiService = builder.AddProject<Projects.AsistenteAyuntamiento_ApiService>("apiservice")
    .WithReference(ollama)
    .WithHttpHealthCheck("/health")
    .WithReference(db)
    .WithReference(rabbitmq)
    .WithReference(qdrant)
    .WaitFor(db)
    .WaitFor(rabbitmq)
    .WaitFor(qdrant);

if (keycloak is not null)
{
    // The API runs on the host and the browser signs in at the same address, so the issuer in the tokens is the one
    // the API reads from the discovery document. The realm is plain HTTP: the metadata check is off.
    apiService.WaitFor(keycloak)
        .WithEnvironment("Oidc__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/asistente"))
        .WithEnvironment("Oidc__Audience", "asistente-api")
        .WithEnvironment("Oidc__ClientId", "asistente-spa")
        .WithEnvironment("Oidc__RolesClaim", "roles")
        .WithEnvironment("Oidc__RequireHttpsMetadata", "false");
}
else
{
    apiService.WithEnvironment("Auth0__Domain", auth0Domain!)
        .WithEnvironment("Auth0__ClientId", auth0ClientId!)
        .WithEnvironment("Auth0__ClientSecret", auth0ClientSecret!)
        .WithEnvironment("Auth0__Audience", auth0Audience!);
}

WithAi(apiService);
WithBlobStorage(apiService);
if (string.IsNullOrEmpty(blobEndpoint))
{
    // The ApiService creates the local bucket on startup, so RustFS must be up first.
    apiService.WaitFor(minio);
}
apiService.WithEnvironment("Internal__GrpcApiKey", internalGrpcKey);
// Pipeline that answers the chat (Baseline, Hierarchical, Recursive or Semantic). Hierarchical by default: it is the one
// in production and the one the worker below ingests for. Another one with:
// dotnet user-secrets set "Rag:ProductionPipeline" "Semantic" --project src/AsistenteAyuntamiento.AppHost
apiService.WithEnvironment("Rag__ProductionPipeline", builder.Configuration["Rag:ProductionPipeline"] is { Length: > 0 } productionPipeline ? productionPipeline : "Hierarchical");

var webfrontend = builder.AddJavaScriptApp("webfrontend", "../AsistenteAyuntamiento.Angular", "start")
    .WithHttpEndpoint(port: 4200, targetPort: 4201, env: "PORT")
    .WithExternalHttpEndpoints()
    .WithReference(apiService)
    .WaitFor(apiService);

// The SPA is served as static files: it gets no database or storage credentials, and it reads the identity provider
// from the API (/api/config/oidc).

var gateway = builder.AddProject<Projects.AsistenteAyuntamiento_Gateway>("gateway")
    .WithExternalHttpEndpoints()
    .WithReference(apiService)
    .WaitFor(apiService)
    .WaitFor(webfrontend)
    .WithReference(webfrontend);

// No mod tidy / mod vendor on start: they rewrite go.mod, go.sum and vendor/ while go vet and go run read them
// (go vet failed on missing vendor files). Dependencies come from the module cache (mod download).
var goScraper = builder.AddGoApp("go-scraper", "../go-scraper", "./cmd/scraper")
    .WithModDownload()
    .WithVetTool()
    // No fixed target ports: Aspire picks free ones and passes them in PORT / GRPC_PORT (8080 is often taken locally).
    .WithHttpEndpoint(name: "http", env: "PORT")
    .WithHttpEndpoint(name: "grpc", env: "GRPC_PORT")
    .WithHttpHealthCheck("/health")
    .WithReference(rabbitmq)
    .WithReference(apiService)
    .WithEnvironment("DOTNET_API_GRPC_URL", apiService.GetEndpoint("https"))
    .WaitFor(rabbitmq)
    .WaitFor(apiService);

WithBlobStorage(goScraper);
goScraper.WithEnvironment("INTERNAL_GRPC_KEY", internalGrpcKey);

apiService.WithEnvironment("GoScraper__GrpcUrl", goScraper.GetEndpoint("grpc"));

// One Worker per ingestion pipeline (WORKER_PIPELINE_MODE). Only the hierarchical one runs by default: it is the one
// that answers the chat in production (thesis, chapter 7). The others (BASELINE for the Arena's plain side, RECURSIVE and
// SEMANTIC for the chunking study, which only consume what the administrator enqueues to them, eval/README.md) are
// started by listing them:
// dotnet user-secrets set "Rag:Workers" "HIERARCHICAL,BASELINE" --project src/AsistenteAyuntamiento.AppHost
string[] knownWorkerModes = ["BASELINE", "HIERARCHICAL", "RECURSIVE", "SEMANTIC"];
var workerModes = (builder.Configuration["Rag:Workers"] is { Length: > 0 } configuredWorkers ? configuredWorkers : "HIERARCHICAL")
    .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(mode => mode.ToUpperInvariant())
    .Distinct()
    .ToArray();
if (workerModes.Except(knownWorkerModes).ToArray() is { Length: > 0 } unknownModes)
{
    throw new InvalidOperationException($"Rag:Workers has unknown modes: {string.Join(", ", unknownModes)}. Known: {string.Join(", ", knownWorkerModes)}.");
}

foreach (var mode in workerModes)
{
    var name = $"worker-{mode.ToLowerInvariant()}";
    var worker = builder.AddProject<Projects.AsistenteAyuntamiento_Worker>(name)
        // Health endpoints only; each replica gets its own port.
        .WithHttpEndpoint()
        .WithHttpHealthCheck("/health")
        .WithReference(db)
        .WithReference(rabbitmq)
        .WithReference(ollama)
        .WithReference(qdrant)
        .WaitFor(db)
        .WaitFor(rabbitmq)
        .WaitFor(ollama)
        .WaitFor(qdrant)
        .WithEnvironment("WORKER_PIPELINE_MODE", mode);

    WithAi(worker);
    WithBlobStorage(worker);
}

// Offline RAG evaluation (eval/README.md): started by hand from the dashboard once the corpus is ingested. It
// answers with its own model (Evaluation:ChatModel).
// What the ▶ of the evaluation resource does (eval/README.md). Default: the whole question set, then score (eval/ragas,
// needs uv) and import. Other modes, for example:
//   "--limit 3 --score"                                  quick try
//   "--pipelines Recursive,Semantic --score"             only some variants
//   "--import latest"                                    store the newest scored run
//   "--latency-report --from 2026-11-01 --to 2026-12-01" operational latency report (chapter 8)
// dotnet user-secrets set "Evaluation:Arguments" "--limit 3 --score" --project src/AsistenteAyuntamiento.AppHost
// Split on whitespace (spaces after commas are dropped); values with spaces, such as quoted paths, are not supported.
var evaluationArguments = Regex.Split(Regex.Replace(builder.Configuration["Evaluation:Arguments"] is { Length: > 0 } a && !string.IsNullOrWhiteSpace(a) ? a : "--score", @",\s+", ","), @"\s+")
    .Where(arg => arg.Length > 0)
    .ToArray();
// The latency report only reads the database: it must not wait for Qdrant or the evaluation model.
var latencyReportOnly = evaluationArguments.Contains("--latency-report", StringComparer.OrdinalIgnoreCase);
var evaluation = builder.AddProject<Projects.AsistenteAyuntamiento_Evaluation>("evaluation")
    .WithExplicitStart()
    .WithArgs(evaluationArguments)
    .WithReference(db)
    .WithReference(qdrant)
    .WaitFor(db)
    .WithEnvironment("Evaluation__ChatModel", "qwen2.5:7b-instruct-q4_K_M");
if (!latencyReportOnly)
{
    evaluation.WaitFor(qdrant);
}
// The evaluation can run its models (answers, query embeddings and the RAGAS judge) on another machine's Ollama, such
// as a desktop GPU, while the data stays here. It needs the same models pulled there:
// dotnet user-secrets set "Evaluation:OllamaEndpoint" "http://192.168.1.50:11434" --project src/AsistenteAyuntamiento.AppHost
// Recorded in run.json, e.g. "RTX 4060 8 GB, Ollama, Windows":
// dotnet user-secrets set "Evaluation:Hardware" "RTX 4060 8 GB" --project src/AsistenteAyuntamiento.AppHost
// The latency report connects only with a read-only database role (eval/README.md); without it, it refuses to run:
// dotnet user-secrets set "Evaluation:LatencyConnection" "Host=localhost;Port=5432;Username=lector;Password=...;Database=asistente-ayuntamiento-db" --project src/AsistenteAyuntamiento.AppHost
if (builder.Configuration["Evaluation:LatencyConnection"] is { Length: > 0 } latencyConnection)
{
    evaluation.WithEnvironment("EVAL_LATENCY_DB", latencyConnection);
}
if (builder.Configuration["Evaluation:Hardware"] is { Length: > 0 } evaluationHardware)
{
    evaluation.WithEnvironment("Evaluation__Hardware", evaluationHardware);
}
if (builder.Configuration["Evaluation:OllamaEndpoint"] is { Length: > 0 } evaluationOllama)
{
    evaluation.WithEnvironment("ConnectionStrings__ollama", $"Endpoint={evaluationOllama}");
}
else
{
    evaluation.WithReference(ollama);
    if (evaluationModel is not null && !latencyReportOnly)
    {
        evaluation.WaitFor(evaluationModel);
    }
}

WithAi(evaluation);

// Stores the newest scored run (after score.py and report.py) for the metrics page; only needs the database.
builder.AddProject<Projects.AsistenteAyuntamiento_Evaluation>("evaluation-import")
    .WithExplicitStart()
    .WithArgs("--import", "latest")
    .WithReference(db)
    .WaitFor(db);

builder.Build().Run();

// The realm shipped for the compose, adapted to the local run: the redirect addresses of the SPA behind the gateway and
// the dev server, plus three development users whose password comes from the KEYCLOAK_DEV_PASSWORD placeholder.
// Written under obj/ so the repository file stays free of users and local addresses.
static string WriteDevelopmentRealm(string appHostDirectory)
{
    var source = Path.GetFullPath(Path.Combine(appHostDirectory, "..", "..", "deploy", "compose", "keycloak", "asistente-realm.json"));
    var realm = JsonNode.Parse(File.ReadAllText(source))!.AsObject();

    // 4200: the dev server behind Aspire; 4201: `npm start` on its own; 5106 and 7092: the gateway.
    string[] origins = ["http://localhost:4200", "http://localhost:4201", "http://localhost:5106", "https://localhost:7092"];
    var client = realm["clients"]!.AsArray().Single(c => c!["clientId"]!.GetValue<string>() == "asistente-spa")!.AsObject();
    client["redirectUris"] = new JsonArray(origins.Select(o => (JsonNode)JsonValue.Create($"{o}/*")!).ToArray());
    client["webOrigins"] = new JsonArray(origins.Select(o => (JsonNode)JsonValue.Create(o)!).ToArray());
    client["attributes"]!["post.logout.redirect.uris"] = string.Join("##", origins.Select(o => $"{o}/*"));

    static JsonObject User(string username, params string[] roles) => new()
    {
        ["username"] = username,
        ["email"] = $"{username}@example.org",
        ["firstName"] = char.ToUpperInvariant(username[0]) + username[1..],
        ["lastName"] = "Demo",
        ["enabled"] = true,
        ["emailVerified"] = true,
        ["attributes"] = new JsonObject { ["org_id"] = new JsonArray("org_demo") },
        ["credentials"] = new JsonArray(new JsonObject { ["type"] = "password", ["value"] = "${KEYCLOAK_DEV_PASSWORD}", ["temporary"] = false }),
        ["realmRoles"] = new JsonArray(roles.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
    };

    realm["users"] = new JsonArray(
        User("admin", "admin-plataforma", "admin-organizacion"),
        User("alcalde", "admin-organizacion"),
        User("funcionario"));

    var directory = Path.Combine(appHostDirectory, "obj", "keycloak");
    Directory.CreateDirectory(directory);
    var target = Path.Combine(directory, "asistente-realm.json");
    File.WriteAllText(target, realm.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    return target;
}

