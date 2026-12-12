## 1. Backend

- [x] 1.1 `ChatRetentionWorker` (Infrastructure/Features/Chat) deleting old sessions and dead letters; register it in `ApiService/Program.cs`; allow-list it in `TenantIsolationTests`
- [x] 1.2 `ChatRetentionWorkerTests` against PostgreSQL (old, recent, mixed, other tenant, dead letters, disabled)
- [x] 1.3 `SourceCitations`: attribution lines per bulletin; update `SourceCitationsTests` and the pipeline tests that compare the appended block
- [x] 1.4 `PromptCatalog`: staff audience and formal register in the answer, expansion and FAQ prompts; update the tests and `memoria/apendices/prompts/*`

## 2. Frontend

- [x] 2.1 Notice under the message box in `chat-input.component.ts`, with `environment.chatRetentionDays` (15) in both environments; spec
- [x] 2.2 Welcome guide: say that it is an AI assistant and what the notice says

## 3. Documentation

- [x] 3.1 `docs/boe_scraper_specification.md` rewritten to the real design
- [x] 3.2 `docs/go-scraper-integration.md` and `docs/README.md`: remove BOPM, Azure and PDF upload
- [x] 3.3 `docs/deploy-dokploy.md`: `Chat:RetentionDays`, provider policy for production, notice text
- [x] 3.4 Thesis: chapter 1 scope, new legal-framework section, chapter 6 BOJA, chapter 9, bibliography (Semantic Kernel title, RAGAS, Huang, Schwaber, legal entries)

## 4. Verification

- [x] 4.1 .NET build, format and tests; Angular tests and build; `openspec validate legal-compliance-notices`
