# LedgerForge Banking Integration Reference

[![CI](https://github.com/SaadLamkadam/ledgerforge-banking-integration/actions/workflows/ci.yml/badge.svg)](https://github.com/SaadLamkadam/ledgerforge-banking-integration/actions/workflows/ci.yml)

Senior banking integration reference repository in C#, ASP.NET Core (.NET 10), SQL Server, EF Core, xUnit, Docker, and GitHub Actions. Delivered in three reviewed slices using synthetic data only, zero secrets, and test-first commits.

> **Honest Pattern Boundary:**
> * Slice 2 (`ReconBank`) demonstrates **managed file transfer (MFT) patterns built from primitives** (SFTP pickup, SHA-256 verification before processing, acknowledgement receipts, retry with backoff, dead-letter folder with reason file, and full audit trail), **not MOVEit product experience**.
> * Slice 3 demonstrates **enterprise integration patterns (EIP) built from primitives** (canonical payment message, SEPA-style and card-style adapters, content-based routing, idempotent consumer, correlation IDs), **not a named ESB product**.

## Delivery Status

* **Slice 1: LedgerForge (COMPLETE, Ready for Review):** Double-entry ledger, `decimal(19,4)` money, balanced-or-rejected postings, serialized `Idempotency-Key` with canonical SHA-256 payload hashing, append-only SHA-256 hash-chained audit log, explicit UTC enforcement, stable RFC 7807 error codes (`LF-1001` to `LF-1012`), resource GET routes matching `201 Created` `Location` headers, `/mentoring`, `/observability`, `19/19` xUnit tests, zero vulnerable transitive NuGet packages, SQL Server 2022 CI.
* **Slice 2: ReconBank (Planned, Waiting for Slice 1 Review):** Statement file reconciliation with breaks queue and MFT lane from primitives.
* **Slice 3: Routing Layer (Planned, Waiting for Slice 2 Review):** Canonical payment message, SEPA-style and card-style adapters, content-based routing, idempotent consumer, and structured logs.

## Architecture (3 Slices)

```mermaid
flowchart LR
  subgraph S3["Slice 3: EIP Routing (Planned)"]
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
  subgraph S2["Slice 2: ReconBank MFT (Planned)"]
    SFTP["SFTP Pickup"] --> HASH["SHA-256 Verify"]
    HASH --> REC["Reconciliation + Breaks Queue"]
    HASH -->|"Invalid / Exhausted"| DLQ["Dead-Letter Folder + Reason File"]
  end
  CBR --> API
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

## Threat Model (STRIDE Summary)

| Threat | Risk | Mitigation in Slice 1 |
| :--- | :--- | :--- |
| **Spoofing** | Replayed or forged duplicate requests | Required `Idempotency-Key` stored atomically with request payload hash |
| **Tampering** | Modified historical balances or audit rows | `SaveChanges` immutability guard (`LF-1009`) plus SHA-256 hash-chained `AuditEvents` |
| **Repudiation** | Missing trace of who posted what | Correlation ID propagation (`X-Correlation-Id`) and append-only audit rows |
| **Information Disclosure** | Secret leaks or PII exposure | Synthetic data only, `.env` gitignored, `.env.example` placeholder values |
| **Denial of Service** | Unbounded malformed or floating-point rounding abuse | Strict `decimal(19,4)` scale validation and bounded request checks |
| **Elevation of Privilege** | Cross-currency or unbalanced ledger corruption | Atomic DB transaction enforces single-currency and balanced debit/credit sum |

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

* **ADRs:** [0001](docs/adr/0001-double-entry-decimal-and-utc-invariants.md), [0002](docs/adr/0002-sql-server-ef-core-and-dual-relational-testing.md), [0003](docs/adr/0003-idempotency-payload-hash-and-immutable-audit-chain.md), [0004](docs/adr/0004-three-slice-roadmap-mft-and-eip-pattern-boundaries.md)
* **Incident Runbooks:** [RB-01 Unbalanced Posting Spike](docs/runbooks/RB-01-unbalanced-posting-spike.md), [RB-02 Idempotency Conflict Storm](docs/runbooks/RB-02-idempotency-conflict-and-replay-storms.md), [RB-03 Audit Hash-Chain Failure](docs/runbooks/RB-03-audit-hash-chain-verification-failure.md)
* **Governance & Onboarding:** [Code Review Checklist](docs/CODE_REVIEW_CHECKLIST.md), [Mentoring Guide](docs/MENTORING.md)
