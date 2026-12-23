# Runbook RB-03: Audit Hash-Chain Verification Failure

## Signal
`GET /api/v1/ledger/audit/verify` returns `valid: false` with a `firstBrokenSequenceNumber`.

## Immediate Triage
1. Halt automated downstream reconciliation or reporting exports.
2. Record the `firstBrokenSequenceNumber` and `reason` (`PreviousHash` vs `EntryHash` mismatch).
3. Inspect SQL Server audit logs and backup snapshots around that sequence number for unauthorized out-of-band updates.

## Recovery
Preserve evidence, restore integrity from verified append-only backups, document the incident postmortem, and rotate database write credentials.
