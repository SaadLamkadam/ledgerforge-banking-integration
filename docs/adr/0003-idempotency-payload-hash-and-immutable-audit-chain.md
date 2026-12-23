# ADR-0003: Idempotency Payload Hashing and Immutable Audit Chain

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
At-least-once network retries can duplicate postings or hide tampering if a client reuses an idempotency key with altered amounts.

## Decision
1. Require `Idempotency-Key` on `POST /api/v1/ledger/transactions` (`LF-1006`).
2. Store a SHA-256 hash of the canonical request payload alongside the cached response. Identical replays return `200 OK` with `replayedFromIdempotency: true`; differing payloads return `409 Conflict` (`LF-1007`).
3. Enforce append-only immutability on `JournalTransaction`, `LedgerEntry`, and `AuditEvent` in `DbContext.SaveChanges` (`LF-1009`), chained via SHA-256 hashes verifiable at `GET /api/v1/ledger/audit/verify`.

## Consequences
* Safe retries never double-post funds.
* Tampered history is immediately detectable by hash-chain verification.
