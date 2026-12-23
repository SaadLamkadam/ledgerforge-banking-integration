# ADR-0001: Double-Entry Decimal Money and Explicit UTC Invariants

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
Financial ledgers fail silently when binary floating-point types introduce rounding drift or when local timezone offsets skew value dates across midnight boundaries.

## Decision
1. All monetary amounts use C# `decimal` mapped to SQL Server `decimal(19,4)` and must be strictly positive with at most 4 decimal places (`LF-1003`).
2. Every posting must contain at least one debit leg and one credit leg (`LF-1002`), share one ISO-4217 currency (`LF-1004`), and balance exactly (`totalDebits == totalCredits`, `LF-1001`).
3. Every `ValueDateUtc` must carry explicit UTC offset `+00:00` (`LF-1008`).

## Consequences
* Zero rounding drift and predictable cross-midnight reporting.
* Callers must explicitly normalize local dates to UTC before submitting.
