# ADR-0005: ReconBank MFT Lane Primitives and Breaks Queue

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
Statement reconciliation pipelines require reliable file pickup, integrity checks prior to parsing, bounded retries with backoff, quarantine of invalid payloads, and human-resolvable breaks tracking.

## Decision
1. Implement a managed file transfer (MFT) lane from primitives (`ISftpPickupClient`, `LocalDirectorySftpPickupClient`, `SshNetSftpPickupClient`, SHA-256 sidecar verification, acknowledgement `.ack.json` receipts, exponential backoff retries, and dead-letter `.reason.json` quarantine).
2. Explicitly label Slice 2 as **MFT patterns built from primitives, not MOVEit product experience**.
3. Persist `ReconFileTransferBatches` and `ReconciliationBreaks` in SQL Server via EF Core migration `AddSlice2ReconBank`, appending every state transition to the SHA-256 hash-chained `AuditEvents` log.

## Consequences
* Zero silent file drops; tampered or malformed files never touch the ledger.
* Operators resolve breaks via audited `POST /api/v1/recon/breaks/{breakId}/resolve`.
