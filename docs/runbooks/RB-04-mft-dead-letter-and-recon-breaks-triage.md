# Runbook RB-04: MFT Dead-Letter and Reconciliation Breaks Triage

* **Scope:** Slice 2 (`ReconBank`) MFT patterns built from primitives (not MOVEit product experience).
* **Trigger:** `ReconFileTransferBatches` shows `Status = DeadLettered` (`LF-2001`, `LF-2002`, `LF-2003`) or rising `Open` rows in `ReconciliationBreaks`.

## Triage Steps
1. Query `GET /api/v1/recon/batches` and inspect `failureCode` and `reasonFilePath`.
2. For `LF-2001` (checksum mismatch): verify upstream sender sidecar generation; do not force-ingest tampered files.
3. For `LF-2002` (malformed CSV): inspect line-level parse error in `.reason.json` for decimal scale (`<= 4`) or non-UTC timestamps.
4. For `LF-2003` (SFTP pickup exhausted): check SFTP connectivity, credentials, and retry metrics.
5. For `Open` breaks: query `GET /api/v1/recon/breaks?status=Open`, reconcile against ledger postings, and resolve with `POST /api/v1/recon/breaks/{breakId}/resolve` plus a clear audit note.
