# ADR-0002: SQL Server, EF Core, and Dual Relational Testing

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
Production banking workloads run on SQL Server, while local developer machines without Docker need fast feedback loops.

## Decision
1. Target SQL Server via EF Core `Microsoft.EntityFrameworkCore.SqlServer` with checked-in EF Core migrations.
2. In `LedgerTestFactory`, run against a live SQL Server 2022 service container in GitHub Actions CI whenever `LEDGERFORGE_TEST_SQLSERVER` is set, and fall back cleanly to an open relational SQLite `:memory:` connection locally.

## Consequences
* Real SQL Server migrations and schema constraints are verified on every pull request in CI.
* Local test execution stays under 1 second even when Docker is stopped.
