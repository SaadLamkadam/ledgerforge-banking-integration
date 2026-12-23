import { describe, expect, it } from 'vitest';
import { SandboxEngine } from '../engine/sandboxEngine';

describe('SandboxEngine (3-slice banking invariants)', () => {
  it('seeds synthetic Malta/SEPA accounts, balanced posting, break, and valid audit chain', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    expect(engine.accounts.length).toBe(4);
    expect(engine.transactions.length).toBe(1);
    expect(engine.breaks.some((b) => b.status === 'Open')).toBe(true);
    const verify = await engine.verifyAuditChain();
    expect(verify.valid).toBe(true);
  });

  it('posts balanced fixed-scale decimal entries and updates balances accurately', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const res = await engine.postTransaction({
      reference: 'T-BAL-1',
      description: 'Balanced test',
      currency: 'EUR',
      valueDateUtc: '2026-12-23T14:00:00Z',
      idempotencyKey: 'k-bal-1',
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit', amount: '10.2550' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit', amount: '10.2550' },
      ],
    });
    expect(res.status).toBe(201);
    expect(engine.getAccountBalance(engine.accounts[0].accountId)).toBe('1260.2550');
  });

  it('rejects unbalanced postings with 422 LF-1001', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const res = await engine.postTransaction({
      reference: 'T-UNB-1',
      description: 'Unbalanced test',
      currency: 'EUR',
      valueDateUtc: '2026-12-23T14:00:00Z',
      idempotencyKey: 'k-unb-1',
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit', amount: '50.0000' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit', amount: '49.9900' },
      ],
    });
    expect(res.status).toBe(422);
    expect(res.errorCode).toBe('LF-1001');
  });

  it('replays identical canonical decimal payloads with 200 and rejects mutation with 409 LF-1007', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const base = {
      reference: 'T-IDM-1',
      description: 'Idempotency test',
      currency: 'eur',
      valueDateUtc: '2026-12-23T14:00:00Z',
      idempotencyKey: 'k-idm-1',
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit' as const, amount: '42.5' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit' as const, amount: '42.5' },
      ],
    };
    const r1 = await engine.postTransaction(base);
    const r2 = await engine.postTransaction({
      ...base,
      currency: 'EUR',
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit', amount: '42.5000' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit', amount: '42.5000' },
      ],
    });
    const r3 = await engine.postTransaction({
      ...base,
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit', amount: '99.0000' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit', amount: '99.0000' },
      ],
    });
    expect(r1.status).toBe(201);
    expect(r2.status).toBe(200);
    expect(r2.data?.replayedFromIdempotency).toBe(true);
    expect(r3.status).toBe(409);
    expect(r3.errorCode).toBe('LF-1007');
  });

  it('rejects non-UTC timestamps with 400 LF-1008', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const res = await engine.postTransaction({
      reference: 'T-UTC-1',
      description: 'Non-UTC test',
      currency: 'EUR',
      valueDateUtc: '2026-12-23T14:00:00+02:00',
      idempotencyKey: 'k-utc-1',
      legs: [
        { accountId: engine.accounts[0].accountId, direction: 'Debit', amount: '10.0000' },
        { accountId: engine.accounts[1].accountId, direction: 'Credit', amount: '10.0000' },
      ],
    });
    expect(res.status).toBe(400);
    expect(res.errorCode).toBe('LF-1008');
  });

  it('quarantines tampered MFT files failing SHA-256 verification with LF-2001', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const csv = 'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\nX,MT-CASH-EUR,Debit,1.0000,EUR,2026-12-23T12:00:00Z\n';
    const res = await engine.processMftStatement('tampered.csv', csv, 'a'.repeat(64));
    expect(res.status).toBe(422);
    expect(res.errorCode).toBe('LF-2001');
    expect(res.data?.status).toBe('DeadLettered');
    expect(res.data?.patternNote).toMatch(/not MOVEit/i);
  });

  it('resolves an open reconciliation break and preserves the SHA-256 audit chain', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const open = engine.breaks.find((b) => b.status === 'Open')!;
    const res = await engine.resolveBreak(open.breakId, 'Matched in test.');
    expect(res.status).toBe(200);
    expect(res.data?.status).toBe('Resolved');
    const verify = await engine.verifyAuditChain();
    expect(verify.valid).toBe(true);
  });

  it('rejects unmasked full card PANs at adapter boundary with 400 LF-3002', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const res = await engine.routeCard({
      rrn: 'RRN-1',
      stan: '123456',
      maskedPanToken: '4111111111111111',
      amount: '15.0000',
      currency: 'EUR',
    });
    expect(res.status).toBe(400);
    expect(res.errorCode).toBe('LF-3002');
  });

  it('routes high-value SEPA transfers to FraudHoldQueue and notes EIP boundary', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    const res = await engine.routeSepa({
      msgId: 'FH-TEST-1',
      endToEndId: 'E2E-FH-1',
      amount: '25000.0000',
      currency: 'EUR',
      debtorIban: 'MT84MALT011000012345MTLCAST001S',
      creditorIban: 'DE89370400440532013000',
      debtorAccountCode: 'MT-CASH-EUR',
      creditorAccountCode: 'MT-SETTLE-EUR',
    });
    expect(res.status).toBe(201);
    expect(res.data?.destination).toBe('FraudHoldQueue');
    expect(res.data?.patternNote).toMatch(/not a named ESB/i);
  });

  it('detects tampered audit chain entries', async () => {
    const engine = new SandboxEngine();
    await engine.seed();
    engine.auditEvents[0].payloadJson = '{"tampered":true}';
    const verify = await engine.verifyAuditChain();
    expect(verify.valid).toBe(false);
  });
});
