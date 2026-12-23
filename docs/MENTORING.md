# Mentoring Guide

This repository is structured to help junior and mid-level engineers learn production banking integration invariants across three slices:

1. **Slice 1 (`LedgerForge` double-entry ledger):** Read `tests/LedgerForge.Tests/Slice1LedgerForgeTests.cs` before `LedgerPostingService.cs`. Trace `POST /api/v1/ledger/transactions` through idempotency lookup, UTC validation, `decimal(19,4)` checks, single-currency checks, `LedgerWriteGate` + `IsolationLevel.Serializable` commit, and SHA-256 audit append.
2. **Slice 2 (`ReconBank` MFT primitives, not MOVEit product experience):** Read `tests/LedgerForge.Tests/Slice2ReconBankTests.cs`. Notice why SHA-256 sidecar verification happens before parsing a single CSV line, how exponential backoff retries handle transient SFTP failures, and why tampered files land in `dead-letter/` with a `.reason.json` file.
3. **Slice 3 (`Routing Layer` EIP primitives, not a named ESB product):** Read `tests/LedgerForge.Tests/Slice3RoutingLayerTests.cs`. Compare the SEPA and card adapters, see how unmasked full PANs are rejected (`LF-3002`), and trace how content-based routing separates Fraud Hold, Breaks Queue, and standard Ledger posting while preserving `X-Correlation-Id`.
