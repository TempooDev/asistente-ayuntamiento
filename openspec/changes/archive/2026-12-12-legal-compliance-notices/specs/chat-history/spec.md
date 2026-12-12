# Spec Delta

## ADDED Requirements

### Requirement: Retention Period
The API SHALL delete every chat session whose last message is older than `Chat:RetentionDays` days (default 15), together with its messages, and every dead-letter copy of a chat message older than that period. A session without messages SHALL count from its creation. A value of 0 or less SHALL disable the cleanup. The cleanup SHALL run when the API starts and every hour, for all tenants, and SHALL log only counts.

#### Scenario: Old conversation
- **WHEN** the last message of a session is 16 days old
- **THEN** the session and its messages SHALL be deleted at the next run

#### Scenario: Recent activity keeps the conversation
- **WHEN** a session was created 20 days ago but has a message from 2 days ago
- **THEN** the session and all its messages SHALL be kept

#### Scenario: Other tenants
- **WHEN** old sessions belong to different tenants
- **THEN** all of them SHALL be deleted in the same run and no session newer than the period SHALL be touched

#### Scenario: Dead letters
- **WHEN** a dead-lettered chat message failed more than `Chat:RetentionDays` days ago
- **THEN** it SHALL be deleted

#### Scenario: Cleanup disabled
- **WHEN** `Chat:RetentionDays` is 0
- **THEN** no session or message SHALL be deleted by the cleanup
