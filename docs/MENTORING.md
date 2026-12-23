# Mentoring Guide

This repository is structured to help junior and mid-level engineers learn production banking integration invariants quickly:

1. **Start with the tests:** Read `tests/LedgerForge.Tests/Slice1LedgerForgeTests.cs` before reading `LedgerPostingService.cs`. Every business rule has one focused assertion.
2. **Trace one balanced posting:** Follow `POST /api/v1/ledger/transactions` through idempotency lookup, UTC validation, `decimal(19,4)` checks, single-currency checks, atomic DB commit, and SHA-256 audit append.
3. **Understand honest boundaries:** Slice 2 (`ReconBank`) teaches MFT patterns from primitives (not MOVEit product experience). Slice 3 teaches EIP routing patterns from primitives (not a named ESB product).
