# Runbook RB-05: Fraud Hold and Routing Breaks Triage

* **Scope:** Slice 3 EIP routing layer (built from primitives, not a named ESB product).
* **Trigger:** Elevated volume on `GET /api/v1/routing/fraud-holds` or `LF-3002`/`LF-3003` rejections on `/observability`.

## Triage Steps
1. For `LF-3002` (unmasked PAN rejected): notify upstream card gateway team immediately; never log raw PANs.
2. For `LF-3003` (routing message conflict): verify upstream sender did not reuse a `MessageId` with a mutated amount or currency.
3. For Fraud Hold items: review `ruleMatched` (`HIGH_VALUE_THRESHOLD`, `BLOCKED_SYNTHETIC_COUNTRY`, `HIGH_RISK_SIGNAL_SCORE`) and correlate via `X-Correlation-Id`.
4. For `BreaksExceptionQueue` items: query `GET /api/v1/recon/breaks?status=Open`, provision missing account or fix currency configuration, and close with an audited note.
