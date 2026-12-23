# Code Review Checklist

- [ ] Are all monetary amounts typed as `decimal` (`decimal(19,4)`) with zero `float` or `double`?
- [ ] Do all mutating ledger endpoints require `Idempotency-Key` and check payload SHA-256 hash?
- [ ] Are all timestamps validated as explicit UTC (`Offset == TimeSpan.Zero`)?
- [ ] Do all error responses use stable `LF-1xxx` codes and RFC 7807 `application/problem+json`?
- [ ] Are append-only rows protected by the `DbContext` immutability guard (`LF-1009`)?
- [ ] Are audit hash-chain appends and idempotency checks serialized (`LedgerWriteGate` + `IsolationLevel.Serializable` on SQL Server) with `DbUpdateException` race recovery?
- [ ] Are request payload hashes canonicalized for decimal scale and currency casing?
- [ ] Are inbound MFT statement files verified by SHA-256 before parsing, with dead-letter `.reason.json` on failure?
- [ ] Do card adapters reject unmasked full PAN values (`LF-3002`) before logging or persistence?
- [ ] Were tests written and confirmed failing before implementing the feature?
- [ ] Is all data synthetic with zero secrets, zero PII, and zero em/en dashes?
