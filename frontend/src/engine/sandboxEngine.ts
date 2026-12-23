export type AccountType = 'Asset' | 'Liability' | 'Revenue' | 'Expense';
export type EntryDirection = 'Debit' | 'Credit';

export interface AccountRecord {
  accountId: string;
  code: string;
  name: string;
  accountType: AccountType;
  currency: string;
  createdAtUtc: string;
}

export interface PostingLeg {
  accountId: string;
  direction: EntryDirection;
  amount: string; // decimal string, up to 4 decimals
}

export interface TransactionRecord {
  transactionId: string;
  reference: string;
  description: string;
  currency: string;
  idempotencyKey: string;
  valueDateUtc: string;
  postedAtUtc: string;
  correlationId: string;
  totalDebits: string;
  totalCredits: string;
  replayedFromIdempotency: boolean;
  legs: PostingLeg[];
}

export interface ReconBatchRecord {
  batchId: string;
  fileName: string;
  expectedSha256: string;
  computedSha256: string;
  status: 'Completed' | 'DeadLettered';
  totalLines: number;
  matchedCount: number;
  breakCount: number;
  failureCode?: string;
  failureReason?: string;
  patternNote: string;
}

export interface ReconBreakRecord {
  breakId: string;
  externalReference: string;
  breakType: 'MissingInLedger' | 'AmountMismatch' | 'CurrencyMismatch';
  status: 'Open' | 'Resolved';
  expectedAmount: string;
  observedLedgerAmount?: string;
  currency: string;
  detail: string;
  resolutionNote?: string;
}

export interface RoutingRecord {
  routingId: string;
  messageId: string;
  channel: 'SepaCreditTransfer' | 'CardAuthorizationSettlement';
  endToEndReference: string;
  amount: string;
  currency: string;
  destination: 'LedgerPosted' | 'FraudHoldQueue' | 'BreaksExceptionQueue';
  ruleMatched: string;
  correlationId: string;
  replayedFromIdempotency: boolean;
  patternNote: string;
}

export interface AuditEventRecord {
  sequenceNumber: number;
  eventType: string;
  correlationId: string;
  entityId: string;
  payloadJson: string;
  previousHash: string;
  entryHash: string;
  occurredAtUtc: string;
}

export interface EngineResult<T = unknown> {
  status: number;
  ok: boolean;
  errorCode?: string;
  title?: string;
  detail?: string;
  correlationId: string;
  data?: T;
}

const SCALE = 10000n;
const GENESIS = 'GENESIS';

export const MFT_PATTERN_NOTE =
  'MFT pattern from primitives (SFTP pickup, SHA-256 verify, ACK receipt, retry backoff, dead-letter reason file), not MOVEit product experience.';
export const EIP_PATTERN_NOTE =
  'Enterprise integration patterns (EIP) built from primitives (canonical message, channel adapters, content-based router, idempotent consumer), not a named ESB product.';

async function sha256Hex(input: string): Promise<string> {
  const bytes = new TextEncoder().encode(input);
  const digest = await crypto.subtle.digest('SHA-256', bytes);
  return Array.from(new Uint8Array(digest))
    .map((b) => b.toString(16).padStart(2, '0'))
    .join('');
}

function parseMinorUnits(value: string): bigint | null {
  const trimmed = value.trim();
  if (!/^\d+(\.\d{1,4})?$/.test(trimmed)) return null;
  const [whole, frac = ''] = trimmed.split('.');
  const minor = BigInt(whole) * SCALE + BigInt(frac.padEnd(4, '0'));
  return minor > 0n ? minor : null;
}

function formatMinorUnits(minor: bigint): string {
  const whole = minor / SCALE;
  const frac = (minor % SCALE).toString().padStart(4, '0');
  return `${whole.toString()}.${frac}`;
}

export class SandboxEngine {
  public accounts: AccountRecord[] = [];
  public transactions: TransactionRecord[] = [];
  public batches: ReconBatchRecord[] = [];
  public breaks: ReconBreakRecord[] = [];
  public routed: RoutingRecord[] = [];
  public auditEvents: AuditEventRecord[] = [];
  private idempotencyMap = new Map<string, { hash: string; tx: TransactionRecord }>();
  private routingIdempMap = new Map<string, { hash: string; record: RoutingRecord }>();

  public async seed(): Promise<void> {
    if (this.accounts.length > 0) return;
    const now = '2026-12-23T12:00:00.000Z';
    this.accounts = [
      { accountId: '10000000-0000-0000-0000-000000000001', code: 'MT-CASH-EUR', name: 'Malta Cash Clearing', accountType: 'Asset', currency: 'EUR', createdAtUtc: now },
      { accountId: '10000000-0000-0000-0000-000000000002', code: 'MT-SETTLE-EUR', name: 'SEPA Settlement Liability', accountType: 'Liability', currency: 'EUR', createdAtUtc: now },
      { accountId: '10000000-0000-0000-0000-000000000003', code: 'MT-CARDS-EUR', name: 'Card Scheme Clearing', accountType: 'Asset', currency: 'EUR', createdAtUtc: now },
      { accountId: '10000000-0000-0000-0000-000000000004', code: 'MT-MERCH-EUR', name: 'Merchant Settlement', accountType: 'Liability', currency: 'EUR', createdAtUtc: now },
    ];
    await this.appendAudit('SYSTEM_SEEDED', 'seed-001', 'sandbox', JSON.stringify({ accounts: 4 }));
    await this.postTransaction({
      reference: 'DEMO-SEPA-001',
      description: 'Seeded balanced SEPA clearing posting',
      currency: 'EUR',
      valueDateUtc: now,
      idempotencyKey: 'seed-tx-001',
      correlationId: 'seed-corr-001',
      legs: [
        { accountId: this.accounts[0].accountId, direction: 'Debit', amount: '1250.0000' },
        { accountId: this.accounts[1].accountId, direction: 'Credit', amount: '1250.0000' },
      ],
    });
    const csv =
      'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n' +
      'DEMO-SEPA-001,MT-CASH-EUR,Debit,1250.0000,EUR,2026-12-23T12:00:00Z\n' +
      'DEMO-SEPA-001,MT-CASH-EUR,Debit,1249.5000,EUR,2026-12-23T12:00:00Z\n';
    await this.processMftStatement('demo-statement.csv', csv, undefined, 'seed-mft-001');
    await this.routeSepa({
      msgId: 'DEMO-FH-001',
      endToEndId: 'E2E-FH-001',
      amount: '15000.0000',
      currency: 'EUR',
      debtorIban: 'MT84MALT011000012345MTLCAST001S',
      creditorIban: 'DE89370400440532013000',
      debtorAccountCode: 'MT-CASH-EUR',
      creditorAccountCode: 'MT-SETTLE-EUR',
      correlationId: 'seed-route-001',
    });
  }

  public getAccountBalance(accountId: string): string {
    const acc = this.accounts.find((a) => a.accountId === accountId);
    if (!acc) return '0.0000';
    let debits = 0n;
    let credits = 0n;
    for (const tx of this.transactions) {
      for (const leg of tx.legs) {
        if (leg.accountId !== accountId) continue;
        const m = parseMinorUnits(leg.amount) ?? 0n;
        if (leg.direction === 'Debit') debits += m;
        else credits += m;
      }
    }
    const bal = acc.accountType === 'Asset' || acc.accountType === 'Expense' ? debits - credits : credits - debits;
    return formatMinorUnits(bal);
  }

  public async postTransaction(input: {
    reference: string;
    description: string;
    currency: string;
    valueDateUtc: string;
    idempotencyKey: string;
    correlationId?: string;
    legs: PostingLeg[];
  }): Promise<EngineResult<TransactionRecord>> {
    const corr = input.correlationId ?? `corr-${Date.now()}`;
    const key = input.idempotencyKey.trim();
    if (!key) {
      return { status: 400, ok: false, errorCode: 'LF-1006', title: 'Missing Idempotency Key', detail: 'Idempotency-Key is required.', correlationId: corr };
    }
    const normCurrency = input.currency.trim().toUpperCase();
    const hashPayload = JSON.stringify({
      reference: input.reference.trim(),
      currency: normCurrency,
      legs: input.legs.map((l) => ({ a: l.accountId, d: l.direction, m: formatMinorUnits(parseMinorUnits(l.amount) ?? 0n) })),
    });
    const hash = await sha256Hex(hashPayload);
    const existing = this.idempotencyMap.get(key);
    if (existing) {
      if (existing.hash !== hash) {
        return { status: 409, ok: false, errorCode: 'LF-1007', title: 'Idempotency Payload Mismatch', detail: 'Key already used with a different payload SHA-256.', correlationId: corr };
      }
      return { status: 200, ok: true, correlationId: corr, data: { ...existing.tx, replayedFromIdempotency: true } };
    }
    if (!input.valueDateUtc.endsWith('Z') && !input.valueDateUtc.endsWith('+00:00')) {
      return { status: 400, ok: false, errorCode: 'LF-1008', title: 'Non-UTC Timestamp', detail: 'ValueDateUtc must be explicit UTC (Z or +00:00).', correlationId: corr };
    }
    let debits = 0n;
    let credits = 0n;
    for (const leg of input.legs) {
      const minor = parseMinorUnits(leg.amount);
      if (minor === null) {
        return { status: 400, ok: false, errorCode: 'LF-1003', title: 'Invalid Monetary Amount', detail: 'Amount must be positive with at most 4 decimals.', correlationId: corr };
      }
      if (leg.direction === 'Debit') debits += minor;
      else credits += minor;
    }
    if (debits !== credits) {
      return {
        status: 422,
        ok: false,
        errorCode: 'LF-1001',
        title: 'Unbalanced Posting',
        detail: `Total debits (${formatMinorUnits(debits)}) do not equal total credits (${formatMinorUnits(credits)}).`,
        correlationId: corr,
      };
    }
    const tx: TransactionRecord = {
      transactionId: crypto.randomUUID(),
      reference: input.reference.trim(),
      description: input.description.trim(),
      currency: normCurrency,
      idempotencyKey: key,
      valueDateUtc: input.valueDateUtc,
      postedAtUtc: new Date().toISOString(),
      correlationId: corr,
      totalDebits: formatMinorUnits(debits),
      totalCredits: formatMinorUnits(credits),
      replayedFromIdempotency: false,
      legs: input.legs,
    };
    this.transactions.unshift(tx);
    this.idempotencyMap.set(key, { hash, tx });
    await this.appendAudit('TRANSACTION_POSTED', corr, tx.transactionId, JSON.stringify({ reference: tx.reference, totalDebits: tx.totalDebits }));
    return { status: 201, ok: true, correlationId: corr, data: tx };
  }

  public async processMftStatement(
    fileName: string,
    csvContent: string,
    overrideSha256?: string,
    correlationId?: string,
  ): Promise<EngineResult<ReconBatchRecord>> {
    const corr = correlationId ?? `mft-${Date.now()}`;
    const computedSha = await sha256Hex(csvContent);
    const expectedSha = (overrideSha256 ?? computedSha).trim().toLowerCase();
    const batchId = crypto.randomUUID();
    if (expectedSha !== computedSha) {
      const dead: ReconBatchRecord = {
        batchId,
        fileName,
        expectedSha256: expectedSha,
        computedSha256: computedSha,
        status: 'DeadLettered',
        totalLines: 0,
        matchedCount: 0,
        breakCount: 0,
        failureCode: 'LF-2001',
        failureReason: 'SHA-256 checksum mismatch prior to processing. Quarantined with .reason.json.',
        patternNote: MFT_PATTERN_NOTE,
      };
      this.batches.unshift(dead);
      await this.appendAudit('MFT_CHECKSUM_REJECTED', corr, batchId, JSON.stringify({ fileName, failureCode: 'LF-2001' }));
      return { status: 422, ok: false, errorCode: 'LF-2001', title: 'MFT Checksum Mismatch', detail: dead.failureReason, correlationId: corr, data: dead };
    }
    const rows = csvContent.split(/\r?\n/).filter(Boolean).slice(1);
    let matched = 0;
    let opened = 0;
    for (const row of rows) {
      const [extRef, accCode, , amountStr, currency] = row.split(',').map((s) => s.trim());
      const tx = this.transactions.find((t) => t.reference === extRef);
      const acc = this.accounts.find((a) => a.code === accCode);
      if (!tx || !acc) {
        this.breaks.unshift({
          breakId: crypto.randomUUID(),
          externalReference: extRef,
          breakType: 'MissingInLedger',
          status: 'Open',
          expectedAmount: amountStr,
          currency,
          detail: `No posted transaction for '${extRef}' on '${accCode}'.`,
        });
        opened++;
        continue;
      }
      const leg = tx.legs.find((l) => l.accountId === acc.accountId);
      if (!leg || leg.amount !== amountStr) {
        this.breaks.unshift({
          breakId: crypto.randomUUID(),
          externalReference: extRef,
          breakType: 'AmountMismatch',
          status: 'Open',
          expectedAmount: amountStr,
          observedLedgerAmount: leg?.amount,
          currency,
          detail: `Statement amount ${amountStr} differs from ledger amount ${leg?.amount ?? 'none'}.`,
        });
        opened++;
        continue;
      }
      matched++;
    }
    const completed: ReconBatchRecord = {
      batchId,
      fileName,
      expectedSha256: expectedSha,
      computedSha256: computedSha,
      status: 'Completed',
      totalLines: rows.length,
      matchedCount: matched,
      breakCount: opened,
      patternNote: MFT_PATTERN_NOTE,
    };
    this.batches.unshift(completed);
    await this.appendAudit('MFT_FILE_RECONCILED', corr, batchId, JSON.stringify({ fileName, matched, opened }));
    return { status: 200, ok: true, correlationId: corr, data: completed };
  }

  public async resolveBreak(breakId: string, note: string): Promise<EngineResult<ReconBreakRecord>> {
    const corr = `brk-${Date.now()}`;
    const brk = this.breaks.find((b) => b.breakId === breakId);
    if (!brk) {
      return { status: 404, ok: false, errorCode: 'LF-2005', title: 'Break Not Found', detail: 'Break ID not found.', correlationId: corr };
    }
    brk.status = 'Resolved';
    brk.resolutionNote = note.trim();
    await this.appendAudit('RECON_BREAK_RESOLVED', corr, breakId, JSON.stringify({ externalReference: brk.externalReference, note: brk.resolutionNote }));
    return { status: 200, ok: true, correlationId: corr, data: { ...brk } };
  }

  public async routeSepa(input: {
    msgId: string;
    endToEndId: string;
    amount: string;
    currency: string;
    debtorIban: string;
    creditorIban: string;
    debtorAccountCode: string;
    creditorAccountCode: string;
    correlationId?: string;
  }): Promise<EngineResult<RoutingRecord>> {
    const corr = input.correlationId ?? `sepa-${Date.now()}`;
    const minor = parseMinorUnits(input.amount);
    if (minor === null) {
      return { status: 400, ok: false, errorCode: 'LF-3001', title: 'Invalid SEPA Payload', detail: 'Positive amount with max 4 decimals required.', correlationId: corr };
    }
    const hash = await sha256Hex(`${input.msgId}|${formatMinorUnits(minor)}|${input.currency.toUpperCase()}`);
    const existing = this.routingIdempMap.get(`SEPA:${input.msgId}`);
    if (existing) {
      if (existing.hash !== hash) {
        return { status: 409, ok: false, errorCode: 'LF-3003', title: 'Routing Message Conflict', detail: 'MessageId already routed with different payload hash.', correlationId: corr };
      }
      return { status: 200, ok: true, correlationId: corr, data: { ...existing.record, replayedFromIdempotency: true } };
    }
    const isFraud = minor >= 10000n * SCALE || input.debtorIban.startsWith('XX') || input.creditorIban.startsWith('XX');
    const debtor = this.accounts.find((a) => a.code === input.debtorAccountCode);
    const creditor = this.accounts.find((a) => a.code === input.creditorAccountCode);
    const destination = isFraud ? 'FraudHoldQueue' : !debtor || !creditor ? 'BreaksExceptionQueue' : 'LedgerPosted';
    const ruleMatched = isFraud ? 'HIGH_VALUE_OR_BLOCKED_COUNTRY' : !debtor || !creditor ? 'MISSING_LEDGER_ACCOUNT' : 'STANDARD_BALANCED_LEDGER_POST';
    const rec: RoutingRecord = {
      routingId: crypto.randomUUID(),
      messageId: input.msgId,
      channel: 'SepaCreditTransfer',
      endToEndReference: input.endToEndId,
      amount: formatMinorUnits(minor),
      currency: input.currency.toUpperCase(),
      destination,
      ruleMatched,
      correlationId: corr,
      replayedFromIdempotency: false,
      patternNote: EIP_PATTERN_NOTE,
    };
    this.routed.unshift(rec);
    this.routingIdempMap.set(`SEPA:${input.msgId}`, { hash, record: rec });
    await this.appendAudit(`PAYMENT_ROUTED_${destination.toUpperCase()}`, corr, rec.routingId, JSON.stringify({ messageId: rec.messageId, ruleMatched }));
    return { status: 201, ok: true, correlationId: corr, data: rec };
  }

  public async routeCard(input: {
    rrn: string;
    stan: string;
    maskedPanToken: string;
    amount: string;
    currency: string;
    correlationId?: string;
  }): Promise<EngineResult<RoutingRecord>> {
    const corr = input.correlationId ?? `card-${Date.now()}`;
    const digitsOnly = input.maskedPanToken.replace(/[\s-]/g, '');
    if (digitsOnly.length >= 13 && /^\d+$/.test(digitsOnly)) {
      return {
        status: 400,
        ok: false,
        errorCode: 'LF-3002',
        title: 'Invalid Card Payload (PCI Guard)',
        detail: 'Unmasked full PAN detected. Only masked or tokenized PAN values are permitted.',
        correlationId: corr,
      };
    }
    const minor = parseMinorUnits(input.amount);
    if (minor === null) {
      return { status: 400, ok: false, errorCode: 'LF-3002', title: 'Invalid Card Payload', detail: 'Invalid monetary amount.', correlationId: corr };
    }
    const rec: RoutingRecord = {
      routingId: crypto.randomUUID(),
      messageId: `${input.rrn}:${input.stan}`,
      channel: 'CardAuthorizationSettlement',
      endToEndReference: input.rrn,
      amount: formatMinorUnits(minor),
      currency: input.currency.toUpperCase(),
      destination: 'LedgerPosted',
      ruleMatched: 'TOKENIZED_CARD_SETTLEMENT',
      correlationId: corr,
      replayedFromIdempotency: false,
      patternNote: EIP_PATTERN_NOTE,
    };
    this.routed.unshift(rec);
    await this.appendAudit('PAYMENT_ROUTED_LEDGERPOSTED', corr, rec.routingId, JSON.stringify({ messageId: rec.messageId, token: input.maskedPanToken }));
    return { status: 201, ok: true, correlationId: corr, data: rec };
  }

  public async verifyAuditChain(): Promise<{ valid: boolean; checkedCount: number; reason: string }> {
    let expectedPrev = GENESIS;
    for (const ev of this.auditEvents) {
      if (ev.previousHash !== expectedPrev) {
        return { valid: false, checkedCount: ev.sequenceNumber, reason: `PreviousHash mismatch at sequence ${ev.sequenceNumber}.` };
      }
      const recomputed = await sha256Hex(`${ev.previousHash}|${ev.sequenceNumber}|${ev.eventType}|${ev.entityId}|${ev.payloadJson}`);
      if (ev.entryHash !== recomputed) {
        return { valid: false, checkedCount: ev.sequenceNumber, reason: `EntryHash mismatch at sequence ${ev.sequenceNumber}.` };
      }
      expectedPrev = ev.entryHash;
    }
    return { valid: true, checkedCount: this.auditEvents.length, reason: 'SHA-256 audit hash chain verified.' };
  }

  private async appendAudit(eventType: string, correlationId: string, entityId: string, payloadJson: string): Promise<void> {
    const seq = this.auditEvents.length + 1;
    const prev = this.auditEvents.length > 0 ? this.auditEvents[this.auditEvents.length - 1].entryHash : GENESIS;
    const hash = await sha256Hex(`${prev}|${seq}|${eventType}|${entityId}|${payloadJson}`);
    this.auditEvents.push({
      sequenceNumber: seq,
      eventType,
      correlationId,
      entityId,
      payloadJson,
      previousHash: prev,
      entryHash: hash,
      occurredAtUtc: new Date().toISOString(),
    });
  }
}
