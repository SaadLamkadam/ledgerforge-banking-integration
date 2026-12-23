# LedgerForge Banking Integration Reference

[![CI](https://github.com/SaadLamkadam/ledgerforge-banking-integration/actions/workflows/ci.yml/badge.svg)](https://github.com/SaadLamkadam/ledgerforge-banking-integration/actions/workflows/ci.yml)

Senior banking integration reference repository in C#, ASP.NET Core (.NET 10), SQL Server, EF Core, xUnit, Docker, and GitHub Actions. Delivered in three reviewed slices using synthetic data only, zero secrets, and test-first commits.

> **Honest Pattern Boundary:**
> * Slice 2 (`ReconBank`) demonstrates **managed file transfer (MFT) patterns built from primitives** (SFTP pickup, SHA-256 verification before processing, acknowledgement receipts, retry with backoff, dead-letter folder with reason file, and full audit trail), **not MOVEit product experience**.
> * Slice 3 demonstrates **enterprise integration patterns (EIP) built from primitives** (canonical payment message, SEPA-style and card-style adapters, content-based routing, idempotent consumer, correlation IDs), **not a named ESB product**.

## Delivery Status

* **Slice 1: LedgerForge (COMPLETE):** Double-entry ledger, `decimal(19,4)` money, balanced-or-rejected postings, serialized `Idempotency-Key` with canonical SHA-256 payload hashing, append-only SHA-256 hash-chained audit log, explicit UTC enforcement, stable RFC 7807 error codes (`LF-1001` to `LF-1012`), resource GET routes matching `201 Created` `Location` headers.
* **Slice 2: ReconBank (COMPLETE):** Statement file reconciliation with breaks queue and MFT lane built from primitives (SFTP pickup via `SSH.NET` or local directory, pre-processing SHA-256 checksum verification, ACK receipts, exponential backoff retries, dead-letter quarantine with `.reason.json` files, audited break resolution, error codes `LF-2001` to `LF-2005`). Explicitly **not MOVEit product experience**.
* **Slice 3: Routing Layer (COMPLETE):** Canonical payment message, SEPA-style and card-style adapters (rejecting unmasked PANs with `LF-3002`), content-based router to Ledger / Fraud Hold / Breaks Queue, idempotent consumer (`LF-3003`), correlation IDs, structured JSON log ring buffer, `/observability`, `/mentoring`. Explicitly **not a named ESB product**.
* **Verification:** `35/35` xUnit tests passing on Relational SQLite AND live SQL Server 2022 + `atmoz/sftp` CI, `0 Warning(s)`, `0` vulnerable NuGet packages, zero em/en dashes.

## Architecture (3 Slices)

```mermaid
flowchart LR
  subgraph S3["Slice 3: EIP Routing (Implemented)"]
    SEPA["SEPA-Style Input"] --> AD["Adapters"]
    CARD["Card-Style Input"] --> AD
    AD --> CAN["Canonical Payment Message"]
    CAN --> CBR["Content-Based Router"]
  end
  subgraph S1["Slice 1: LedgerForge (Implemented)"]
    API["ASP.NET Core API"] --> IDEMP["Idempotency Gate (SHA-256)"]
    IDEMP --> POST["Double-Entry Posting Engine"]
    POST --> DB["SQL Server / EF Core decimal(19,4)"]
    POST --> AUD["Immutable Hash-Chained Audit Log"]
    API --> OBS["/observability and /mentoring"]
  end
  subgraph S2["Slice 2: ReconBank MFT (Implemented)"]
    SFTP["SFTP Pickup"] --> HASH["SHA-256 Verify"]
    HASH --> REC["Reconciliation + Breaks Queue"]
    HASH -->|"Invalid / Exhausted"| DLQ["Dead-Letter Folder + Reason File"]
  end
  CBR -->|"Standard"| API
  CBR -->|"Fraud Rule"| FH["Fraud Hold Queue"]
  CBR -->|"Missing Account / FX"| REC
  REC --> API
```

## Stable Error Codes (RFC 7807 `application/problem+json`)

| Code | HTTP | Name | Meaning |
| :--- | ---: | :--- | :--- |
| `LF-1001` | `422` | `UNBALANCED_POSTING` | Total debits do not equal total credits |
| `LF-1002` | `422` | `INSUFFICIENT_POSTING_LEGS` | Requires at least one debit leg and one credit leg |
| `LF-1003` | `400` | `INVALID_MONETARY_AMOUNT` | Amount must be strictly positive with at most 4 decimal places |
| `LF-1004` | `422` | `CURRENCY_MISMATCH` | Transaction and all legs must share the same 3-letter ISO-4217 currency |
| `LF-1005` | `404` | `ACCOUNT_NOT_FOUND` | Referenced account does not exist |
| `LF-1006` | `400` | `MISSING_IDEMPOTENCY_KEY` | `Idempotency-Key` header is required on posting endpoints |
| `LF-1007` | `409` | `IDEMPOTENCY_PAYLOAD_MISMATCH` | Same key reused with a different request payload SHA-256 digest |
| `LF-1008` | `400` | `NON_UTC_TIMESTAMP` | `ValueDateUtc` must use explicit UTC (`+00:00` / trailing `Z`) |
| `LF-1009` | `409` | `IMMUTABLE_LEDGER_VIOLATION` | Attempted update or delete on append-only ledger or audit rows |
| `LF-1010` | `409` | `DUPLICATE_ACCOUNT_CODE` | Account code already exists |
| `LF-1011` | `400` | `INVALID_ACCOUNT_REQUEST` | Account code and name are required |
| `LF-1012` | `404` | `TRANSACTION_NOT_FOUND` | Referenced journal transaction does not exist |
| `LF-2001` | `422` | `RECON_CHECKSUM_MISMATCH` | Inbound statement SHA-256 failed before processing (dead-lettered) |
| `LF-2002` | `422` | `RECON_MALFORMED_STATEMENT` | Statement CSV syntax, scale, or UTC timestamp invalid (dead-lettered) |
| `LF-2003` | `503` | `RECON_PICKUP_EXHAUSTED` | SFTP pickup exhausted exponential backoff retry budget |
| `LF-2004` | `409` | `RECON_DUPLICATE_FILE` | Identical file name and checksum already reconciled |
| `LF-2005` | `404` | `RECON_BREAK_NOT_FOUND` | Referenced break or batch ID not found, or empty resolution note |
| `LF-3001` | `400` | `INVALID_SEPA_PAYLOAD` | SEPA-style input validation failed |
| `LF-3002` | `400` | `INVALID_CARD_PAYLOAD` | Card-style validation failed (including unmasked full PAN detection) |
| `LF-3003` | `409` | `ROUTING_MESSAGE_CONFLICT` | Duplicate `MessageId` received with a mutated payload hash |

## Threat Model (STRIDE Summary)

| Threat | Risk | Mitigation Across Slices 1 to 3 |
| :--- | :--- | :--- |
| **Spoofing** | Replayed or forged duplicate requests | Required `Idempotency-Key` (Slice 1) and `(Channel, MessageId)` idempotent consumer (Slice 3) with canonical SHA-256 hash |
| **Tampering** | Modified historical balances, statements, or audit rows | `SaveChanges` immutability guard (`LF-1009`), SHA-256 hash-chained `AuditEvents`, and pre-parse MFT SHA-256 verification (`LF-2001`) |
| **Repudiation** | Missing trace of who posted or routed what | Correlation ID propagation (`X-Correlation-Id`), structured log buffer, `.ack.json` receipts, and `.reason.json` quarantine files |
| **Information Disclosure** | Secret leaks, PII, or raw card PAN exposure | Synthetic data only, `.env` gitignored, and unmasked full PAN rejection at the card adapter boundary (`LF-3002`) |
| **Denial of Service** | Unbounded malformed files or transient SFTP outages | Strict `decimal(19,4)` scale checks, bounded exponential backoff retries (`LF-2003`), and dead-letter quarantine |
| **Elevation of Privilege** | Cross-currency, unbalanced, or high-risk posting | Atomic `Serializable` DB transactions enforce balanced sums, single currency, and content-based Fraud Hold queue routing |

## Local Run & Test

```bash
# Run unit and integration tests (uses SQLite :memory: locally; SQL Server 2022 in CI)
dotnet build -c Release
dotnet test -c Release --no-build --nologo

# Run API locally with SQLite
DATABASE_PROVIDER=sqlite dotnet run --project src/LedgerForge.Api

# Run API with SQL Server 2022 via Docker Compose (set MSSQL_SA_PASSWORD in local .env)
docker compose up --build
```

## Engineering Documentation

* **ADRs:** [0001](docs/adr/0001-double-entry-decimal-and-utc-invariants.md), [0002](docs/adr/0002-sql-server-ef-core-and-dual-relational-testing.md), [0003](docs/adr/0003-idempotency-payload-hash-and-immutable-audit-chain.md), [0004](docs/adr/0004-three-slice-roadmap-mft-and-eip-pattern-boundaries.md), [0005](docs/adr/0005-reconbank-mft-lane-primitives-and-breaks-queue.md), [0006](docs/adr/0006-canonical-payment-message-and-content-based-routing.md)
* **Incident Runbooks:** [RB-01 Unbalanced Posting Spike](docs/runbooks/RB-01-unbalanced-posting-spike.md), [RB-02 Idempotency Conflict Storm](docs/runbooks/RB-02-idempotency-conflict-and-replay-storms.md), [RB-03 Audit Hash-Chain Failure](docs/runbooks/RB-03-audit-hash-chain-verification-failure.md), [RB-04 MFT Dead-Letter & Breaks Triage](docs/runbooks/RB-04-mft-dead-letter-and-recon-breaks-triage.md), [RB-05 Fraud Hold & Routing Breaks Triage](docs/runbooks/RB-05-fraud-hold-and-routing-breaks-triage.md)
* **Governance & Onboarding:** [Code Review Checklist](docs/CODE_REVIEW_CHECKLIST.md), [Mentoring Guide](docs/MENTORING.md)
