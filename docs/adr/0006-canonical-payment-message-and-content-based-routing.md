# ADR-0006: Canonical Payment Message and Content-Based Routing

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
SEPA credit transfers and card clearing settlements arrive with incompatible schemas and risk profiles.

## Decision
1. Translate both channels via dedicated adapters (`PaymentAdapters.FromSepa` and `PaymentAdapters.FromCard`) into a single immutable `CanonicalPaymentMessage`.
2. Enforce PCI-aware input hygiene by rejecting unmasked full PAN values at the card adapter boundary (`LF-3002`).
3. Apply an Idempotent Consumer check keyed by `(Channel, MessageId)` with canonical SHA-256 payload hashing (`LF-3003` on conflict).
4. Evaluate deterministic content-based routing rules: Fraud Hold Queue first, Breaks Exception Queue second, balanced double-entry Ledger posting third.
5. Explicitly label Slice 3 as **enterprise integration patterns (EIP) built from primitives, not a named ESB product**.

## Consequences
* Channel formats remain decoupled from the double-entry ledger core.
* Every routing decision propagates `X-Correlation-Id` into structured logs and the SHA-256 hash-chained `AuditEvents` table.
