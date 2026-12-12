## Why

The Comisión de TFG asked (10 December 2026) for a broader description of the legal framework of the project (AI Act, GDPR) and for the amended anteproyecto to describe how the system meets it. The audit of the code against that text (12 December 2026) found gaps:
- No notice says that the user talks to an AI, that its answers are informative and not official, or that personal data should not be typed in a query (AI Act art. 50.1; GDPR art. 5).
- Answers cite their sources with links but do not carry the attribution the BOE reuse conditions require («Basado en datos de la Agencia Estatal Boletín Oficial del Estado»).
- Chat history has no retention limit; only manual deletion exists (GDPR art. 5.1.e).
- The plain-language prompts address the "ciudadano" and use «tú», while the system is for administrative staff of town councils and other public bodies.
- `docs/boe_scraper_specification.md` says the BOE open-data API is avoided; the scraper uses it for the daily summary. `docs/go-scraper-integration.md` still lists BOPM and Azure, which are out of scope.

## What Changes

- The chat shows a permanent notice under the message box: AI assistant, informative and non-official answers (check the official document), no personal data in queries, conversations kept N days.
- The "Fuentes consultadas" block ends with the attribution of every bulletin it cites (BOE, BOJA).
- A background worker in the API deletes chat sessions (and their messages) whose last message is older than `Chat:RetentionDays` (default 15), and the dead-letter copies of chat messages older than that.
- The answer, query-expansion and question-generation prompts address the administrative staff of town councils and public bodies, in a respectful register without «tú».
- Documentation: the BOE scraper specification describes the real design (API for the summary, XML for each document, BOJA through Atom feeds and index pages); stale BOPM/Azure mentions are removed; the deployment guide states the retention period and the provider policy for production (self-hosted open-source models, or providers that commit not to train on the content).

## Capabilities

### New Capabilities
- `ai-transparency`: notices, source attribution and the audience of the answers.

### Modified Capabilities
- `chat-history`: retention period.

## Impact

- Application (`PromptCatalog`, `SourceCitations`), Infrastructure (new worker), ApiService (registration), Angular (chat input, welcome guide, environments), docs, thesis (chapter 4 legal framework, chapter 6, bibliography), tests.
- The chunking study and the RAGAS runs used the previous prompt wording; their figures describe that wording. The change only alters the addressee and register, not the grounding rules.
- No schema change and no migration.

## Non-goals

- Arena battles keep the user's question and both answers for the study; their retention is not changed here.
- No consent screen, no data-subject export, no automatic detection of personal data in queries.
- No change to the retrieval, the pipelines or the models.
