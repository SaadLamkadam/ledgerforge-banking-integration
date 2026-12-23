# ADR-0004: Three-Slice Roadmap and Honest MFT/EIP Pattern Boundaries

* **Status:** Accepted
* **Date:** 2026-12-23

## Context
Claiming vendor product experience when demonstrating open-source patterns erodes engineering trust.

## Decision
1. Deliver this repository in three reviewed slices: Slice 1 (`LedgerForge`), Slice 2 (`ReconBank`), and Slice 3 (`Routing Layer`).
2. Label Slice 2 explicitly as **managed file transfer (MFT) patterns built from primitives, not MOVEit product experience**.
3. Label Slice 3 explicitly as **enterprise integration patterns (EIP) built from primitives, not a named ESB product**.

## Consequences
* Reviewers evaluate real architectural depth and honest communication.
