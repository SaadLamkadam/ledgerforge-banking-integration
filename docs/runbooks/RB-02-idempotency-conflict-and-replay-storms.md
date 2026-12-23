# Runbook RB-02: Idempotency Conflict and Replay Storm (`LF-1007`)

## Signal
Spike in `LF-1007` (`409 Conflict`) or high `IdempotencyReplays` on `/observability`.

## Immediate Triage
1. Distinguish benign network retries (`200 OK`, `replayedFromIdempotency: true`) from `LF-1007` payload mismatches.
2. For `LF-1007`, compare the upstream caller's key generation strategy (likely reusing a static reference or timestamp instead of a per-intent key).

## Recovery
Require upstream callers to mint a deterministic key per unique payment intent and retain the original key only across retries of the identical payload.
