# Runbook RB-01: Unbalanced Posting Spike (`LF-1001`)

## Signal
Rising `LF-1001` count on `/observability`.

## Immediate Triage
1. Confirm zero partial entries were committed (Slice 1 wraps all postings in a single DB transaction).
2. Group recent `LF-1001` rejections by `X-Correlation-Id` and upstream client reference.
3. Check for rounding bugs where an upstream service converts `decimal` amounts to `float` or omits fee legs.

## Recovery
Fix the upstream producer rounding or leg mapping, replay using a fresh `Idempotency-Key`, and verify `GET /api/v1/ledger/audit/verify` remains `valid: true`.
