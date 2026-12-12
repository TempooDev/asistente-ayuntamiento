# ai-transparency Specification

## Purpose
Tell the users that they talk to an AI system whose answers are informative, credit the official bulletins the answers are built from, and address the answers to the staff of town councils and public bodies, as the AI Act (art. 50), the GDPR and the bulletins' reuse conditions require.

## Requirements

### Requirement: AI and Data Notice in the Chat
The chat SHALL show, permanently under the message box, a notice stating that the assistant is an artificial intelligence system, that its answers are informative and not official and must be checked in the official document, that personal data should not be written in queries, and the number of days conversations are kept.

#### Scenario: User opens the chat
- **WHEN** a signed-in user opens the chat page
- **THEN** the notice SHALL be visible without any action and SHALL show the configured retention period

#### Scenario: Connection problem
- **WHEN** the connection to the server is down and the input shows its connection message
- **THEN** the notice SHALL remain visible

### Requirement: Source Attribution
Every answer that lists consulted documents SHALL end, after the "Fuentes consultadas" list, with one attribution line for each bulletin among them: «Basado en datos de la Agencia Estatal Boletín Oficial del Estado» for the BOE and «Fuente de los datos: Boletín Oficial de la Junta de Andalucía» for the BOJA.

#### Scenario: Answer that cites a BOE document
- **WHEN** the documents sent to the model include a BOE document
- **THEN** the answer SHALL end with the BOE attribution and a link to https://www.boe.es

#### Scenario: Answer that cites both bulletins
- **WHEN** the documents include BOE and BOJA documents
- **THEN** both attribution lines SHALL be present, once each

#### Scenario: Answer without sources
- **WHEN** no document was sent to the model
- **THEN** no "Fuentes consultadas" block and no attribution SHALL be added

### Requirement: Answers Address Administrative Staff
The prompts that generate answers, expand queries and write frequently asked questions SHALL address the administrative staff of town councils and public bodies and SHALL NOT address the answer to the citizen or use the informal «tú».

#### Scenario: Plain-language answer prompt
- **WHEN** the answer prompt is built
- **THEN** it SHALL name the personal administrativo of town councils and public bodies as the reader, ask for the formal register, and keep the rule to answer only from the supplied documents
