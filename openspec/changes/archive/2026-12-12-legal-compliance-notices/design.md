## Context

The notices and the retention are small, but they touch the chat UI, the database cleanup and the text of the answers. The legal text they implement is in the amended anteproyecto (AI Act arts. 4 and 50, GDPR art. 5, BOE reuse conditions) and in the new section "Marco normativo" of the thesis.

## Decisions

- **Notice in the UI, attribution in the text.** The notice (AI, non-official, no personal data, retention) is static text under the message box, so it is always visible and does not alter the stored answers. The attribution goes in the generated "Fuentes consultadas" block because it depends on which bulletins the answer cites, and the pipelines already append that block (the evaluation runs leave it out, so the scored answers are unchanged).
- **Retention counts from the last message.** A conversation is deleted `RetentionDays` after its last message (or after its creation if it has none). Deleting only old messages would leave conversations that lose their beginning. Messages go with their session (cascade).
- **One worker, every tenant.** The cleanup is operational, not a user request, so it runs without tenant and bypasses the tenant filters (`IgnoreQueryFilters`, allow-listed). It runs at start and then every hour; it logs counts, never content.
- **Dead letters follow the same period.** `chat.FailedChatMessages` holds message content, so its rows older than the period (by `FailedAt`) are deleted too.
- **Configuration.** `Chat:RetentionDays` (default 15; 0 or negative disables the cleanup). The Angular text reads `environment.chatRetentionDays`, which must be kept equal to it.
- **Audience.** Prompts say "personal administrativo de ayuntamientos y organismos públicos" and use the formal register. The grounding rules (only the supplied documents, say so when they do not answer) are untouched.

## Risks

- The retention is deleted data: a wrong cutoff would lose conversations. The cutoff is computed from the clock in UTC and covered by tests with sessions on both sides.
- The UI figure and `Chat:RetentionDays` can drift apart; both are documented next to each other in the deployment guide.
