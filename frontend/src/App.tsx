import { useEffect, useRef, useState } from 'react';
import { SandboxEngine, type EngineResult } from './engine/sandboxEngine';

type ThemeMode = 'auto' | 'dark' | 'light';

export function App() {
  const engineRef = useRef<SandboxEngine>(new SandboxEngine());
  const [, setVersion] = useState(0);
  const [statusMsg, setStatusMsg] = useState('Ready. Deterministic browser sandbox active using Web Crypto SHA-256.');
  const [lastReceipt, setLastReceipt] = useState<string>('Click any action below to inspect the JSON or RFC 7807 response.');
  const [filter, setFilter] = useState('');
  const [theme, setTheme] = useState<ThemeMode>('auto');
  const [consentOn, setConsentOn] = useState(false);

  const rerender = () => setVersion((v) => v + 1);

  useEffect(() => {
    void engineRef.current.seed().then(() => {
      rerender();
    });
  }, []);

  useEffect(() => {
    if (theme === 'auto') {
      document.documentElement.removeAttribute('data-theme');
    } else {
      document.documentElement.setAttribute('data-theme', theme);
    }
  }, [theme]);

  const showResult = (label: string, result: EngineResult | Record<string, unknown>) => {
    setLastReceipt(JSON.stringify(result, null, 2));
    const status = typeof (result as EngineResult).status === 'number' ? ` (HTTP ${(result as EngineResult).status})` : '';
    setStatusMsg(`${label} completed${status}.`);
    rerender();
  };

  const eng = engineRef.current;
  const openBreaks = eng.breaks.filter((b) => b.status === 'Open');
  const fraudHolds = eng.routed.filter((r) => r.destination === 'FraudHoldQueue');
  const q = filter.trim().toLowerCase();

  const visibleAccounts = eng.accounts.filter(
    (a) => !q || `${a.code} ${a.name} ${a.accountType} ${a.currency}`.toLowerCase().includes(q),
  );

  const cycleTheme = () => {
    const order: ThemeMode[] = ['auto', 'dark', 'light'];
    setTheme(order[(order.indexOf(theme) + 1) % order.length]);
  };

  return (
    <>
      <div className="scroll-progress" aria-hidden="true" />
      <a href="#main" className="skip-link">
        Skip to main content
      </a>

      <header className="site-header">
        <div className="shell header-inner">
          <a href="#top" className="brand">
            <svg width="16" height="16" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.5" aria-hidden="true" focusable="false">
              <path d="M2 13L13 2M2 7H7M9 14H14" />
            </svg>
            <span>LEDGERFORGE.UI</span>
          </a>
          <nav aria-label="Primary">
            <ul className="nav-list">
              <li><a href="#ledger">Ledger</a></li>
              <li><a href="#recon">ReconBank MFT</a></li>
              <li><a href="#routing">EIP Routing</a></li>
              <li><a href="#receipt">Receipt</a></li>
              <li>
                <button type="button" onClick={cycleTheme} aria-label="Switch color theme">
                  Theme: {theme.charAt(0).toUpperCase() + theme.slice(1)}
                </button>
              </li>
            </ul>
          </nav>
        </div>
      </header>

      <main id="main" className="shell">
        <section id="top" className="hero sm" aria-labelledby="hero-heading">
          <div>
            <span className="badge badge-accent">Sandbox Mode: Web Crypto SHA-256</span>
            <h1 id="hero-heading">Test all three banking slices live.</h1>
            <p>
              This React console mirrors our C# ASP.NET Core and SQL Server 2022 backend. Run checks in your browser and inspect each JSON receipt.
            </p>
            <p className="note">
              <strong>Honest Boundaries:</strong> ReconBank uses MFT patterns from primitives, not MOVEit product experience. Routing uses EIP patterns from primitives, not a named ESB product. All data is synthetic.
            </p>
            <div className="actions">
              <button
                type="button"
                className="btn btn-primary"
                onClick={async () => {
                  const res = await eng.verifyAuditChain();
                  showResult('SHA-256 audit chain verification', res);
                }}
              >
                Get Started: Verify Audit Chain
              </button>
              <a href="https://github.com/SaadLamkadam/ledgerforge-banking-integration" className="btn">
                View Source &amp; CI (35/35)
              </a>
            </div>
          </div>

          <aside className="panel" aria-label="Live sandbox counters">
            <span className="kpi-label">Live 3-Slice Sandbox State</span>
            <div className="kpi-grid">
              <div>
                <span className="kpi-num">{eng.accounts.length}</span>
                <span className="kpi-label">Accounts</span>
              </div>
              <div>
                <span className="kpi-num">{eng.transactions.length}</span>
                <span className="kpi-label">Journal Postings</span>
              </div>
              <div>
                <span className="kpi-num">{openBreaks.length}</span>
                <span className="kpi-label">Open Recon Breaks</span>
              </div>
              <div>
                <span className="kpi-num">{fraudHolds.length}</span>
                <span className="kpi-label">Fraud Holds</span>
              </div>
            </div>
            <div className="note" role="status" aria-live="polite">
              {statusMsg}
            </div>
          </aside>
        </section>

        <section id="ledger" aria-labelledby="ledger-heading">
          <div className="alt-row">
            <div>
              <h2 id="ledger-heading">Slice 1: LedgerForge Double-Entry Core</h2>
              <p>
                Post fixed-scale money (<code>10^-4</code>, like SQL Server <code>decimal(19,4)</code>). Every write checks balance, key hash, and audit chain.
              </p>
              <div className="actions">
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={async () => {
                    if (eng.accounts.length < 2) return;
                    const res = await eng.postTransaction({
                      reference: `UI-BAL-${Date.now()}`,
                      description: 'Balanced posting from React console',
                      currency: 'EUR',
                      valueDateUtc: new Date().toISOString(),
                      idempotencyKey: `ui-bal-${Date.now()}`,
                      legs: [
                        { accountId: eng.accounts[0].accountId, direction: 'Debit', amount: '50.0000' },
                        { accountId: eng.accounts[1].accountId, direction: 'Credit', amount: '50.0000' },
                      ],
                    });
                    showResult('Post balanced 50.0000 EUR', res);
                  }}
                >
                  Post Balanced 50.00 EUR
                </button>
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    if (eng.accounts.length < 2) return;
                    const res = await eng.postTransaction({
                      reference: `UI-UNB-${Date.now()}`,
                      description: 'Intentional unbalanced rejection test',
                      currency: 'EUR',
                      valueDateUtc: new Date().toISOString(),
                      idempotencyKey: `ui-unb-${Date.now()}`,
                      legs: [
                        { accountId: eng.accounts[0].accountId, direction: 'Debit', amount: '100.0000' },
                        { accountId: eng.accounts[1].accountId, direction: 'Credit', amount: '99.0000' },
                      ],
                    });
                    showResult('Test LF-1001 unbalanced rejection', res);
                  }}
                >
                  Test LF-1001 Unbalanced
                </button>
              </div>
            </div>

            <div className="panel">
              <form role="search" className="filter-bar" onSubmit={(e) => e.preventDefault()}>
                <div className="filter-field">
                  <label htmlFor="account-filter">Filter synthetic accounts</label>
                  <input
                    id="account-filter"
                    type="search"
                    value={filter}
                    onChange={(e) => setFilter(e.target.value)}
                    placeholder="Type MT-CASH, Asset, or EUR"
                  />
                </div>
                <button type="button" className="btn btn-ghost" onClick={() => setFilter('')}>
                  Reset
                </button>
              </form>
              <div className="table-wrap">
                <table>
                  <caption>Seeded synthetic accounts and computed balances.</caption>
                  <thead>
                    <tr>
                      <th scope="col">Code</th>
                      <th scope="col">Type</th>
                      <th scope="col">Balance</th>
                    </tr>
                  </thead>
                  <tbody>
                    {visibleAccounts.map((a) => (
                      <tr key={a.accountId}>
                        <td><code>{a.code}</code></td>
                        <td>{a.accountType}</td>
                        <td className="num">{eng.getAccountBalance(a.accountId)} {a.currency}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </section>

        <section id="recon" aria-labelledby="recon-heading">
          <div className="alt-row flip">
            <div>
              <h2 id="recon-heading">Slice 2: ReconBank MFT Lane</h2>
              <p>
                Simulate SFTP pickup with SHA-256 checks before parse. Bad files go to dead-letter with a reason file. Built from primitives, not MOVEit.
              </p>
              <div className="actions">
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    const csv =
                      'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n' +
                      'DEMO-SEPA-001,MT-CASH-EUR,Debit,1250.0000,EUR,2026-12-23T12:00:00Z\n';
                    const res = await eng.processMftStatement(`valid-${Date.now()}.csv`, csv);
                    showResult('MFT valid statement poll', res);
                  }}
                >
                  Poll Valid Statement
                </button>
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    const csv =
                      'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n' +
                      'BAD,MT-CASH-EUR,Debit,1.0000,EUR,2026-12-23T12:00:00Z\n';
                    const res = await eng.processMftStatement(`tampered-${Date.now()}.csv`, csv, 'a'.repeat(64));
                    showResult('MFT tampered checksum LF-2001', res);
                  }}
                >
                  Test LF-2001 Tampered File
                </button>
              </div>
            </div>
            <div className="panel">
              <h3>Breaks Queue ({openBreaks.length} Open)</h3>
              {eng.breaks.length === 0 ? (
                <p>No breaks queued.</p>
              ) : (
                <div className="table-wrap">
                  <table>
                    <caption>Reconciliation breaks requiring operator review.</caption>
                    <thead>
                      <tr>
                        <th scope="col">Reference</th>
                        <th scope="col">Type</th>
                        <th scope="col">Action</th>
                      </tr>
                    </thead>
                    <tbody>
                      {eng.breaks.slice(0, 5).map((b) => (
                        <tr key={b.breakId}>
                          <td><code>{b.externalReference}</code></td>
                          <td>{b.breakType} ({b.status})</td>
                          <td>
                            {b.status === 'Open' ? (
                              <button
                                type="button"
                                className="btn"
                                onClick={async () => {
                                  const res = await eng.resolveBreak(b.breakId, 'Resolved via React operator console.');
                                  showResult('Resolve break', res);
                                }}
                              >
                                Resolve
                              </button>
                            ) : (
                              <span>Closed</span>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        </section>

        <figure className="pacing-break">
          <blockquote className="pull-quote">
            "Every action gives a real hash, a clear error code, and an audit log."
          </blockquote>
          <figcaption>LedgerForge Banking Integration Reference, Gzira, Malta.</figcaption>
        </figure>

        <section id="routing" aria-labelledby="routing-heading">
          <div className="alt-row">
            <div>
              <h2 id="routing-heading">Slice 3: EIP Canonical Payment Routing</h2>
              <p>
                Map SEPA and card inputs to one message. Block full raw card numbers (<code>LF-3002</code>). Route by rule. Built from primitives, not a named ESB.
              </p>
              <div className="actions">
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    const res = await eng.routeSepa({
                      msgId: `SEPA-${Date.now()}`,
                      endToEndId: 'E2E-UI-1',
                      amount: '85.2500',
                      currency: 'EUR',
                      debtorIban: 'MT84MALT011000012345MTLCAST001S',
                      creditorIban: 'DE89370400440532013000',
                      debtorAccountCode: 'MT-CASH-EUR',
                      creditorAccountCode: 'MT-SETTLE-EUR',
                    });
                    showResult('Route SEPA transfer', res);
                  }}
                >
                  Route SEPA Transfer
                </button>
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    const res = await eng.routeSepa({
                      msgId: `FH-${Date.now()}`,
                      endToEndId: 'E2E-FH-UI',
                      amount: '18500.0000',
                      currency: 'EUR',
                      debtorIban: 'MT84MALT011000012345MTLCAST001S',
                      creditorIban: 'DE89370400440532013000',
                      debtorAccountCode: 'MT-CASH-EUR',
                      creditorAccountCode: 'MT-SETTLE-EUR',
                    });
                    showResult('Trigger Fraud Hold', res);
                  }}
                >
                  Trigger Fraud Hold
                </button>
                <button
                  type="button"
                  className="btn"
                  onClick={async () => {
                    const res = await eng.routeCard({
                      rrn: `RRN-${Date.now()}`,
                      stan: '123456',
                      maskedPanToken: '4111111111111111',
                      amount: '25.0000',
                      currency: 'EUR',
                    });
                    showResult('Test LF-3002 unmasked PAN guard', res);
                  }}
                >
                  Test LF-3002 PAN Guard
                </button>
              </div>
            </div>
            <div className="panel">
              <h3>Recent Routed Decisions ({eng.routed.length})</h3>
              <div className="table-wrap">
                <table>
                  <caption>Content-based routing decisions across channels.</caption>
                  <thead>
                    <tr>
                      <th scope="col">Message</th>
                      <th scope="col">Destination</th>
                      <th scope="col">Amount</th>
                    </tr>
                  </thead>
                  <tbody>
                    {eng.routed.slice(0, 5).map((r) => (
                      <tr key={r.routingId}>
                        <td><code>{r.messageId}</code></td>
                        <td>{r.destination}</td>
                        <td className="num">{r.amount} {r.currency}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </section>

        <section id="receipt" className="sm" aria-labelledby="receipt-heading">
          <h2 id="receipt-heading">JSON / RFC 7807 Receipt Inspector</h2>
          <p>Inspect the exact structured output or RFC 7807 problem response for your most recent action.</p>
          <pre aria-live="polite">{lastReceipt}</pre>
        </section>

        <section id="faq" className="sm" aria-labelledby="faq-heading">
          <h2 id="faq-heading">Architecture &amp; Credibility FAQ</h2>
          <details>
            <summary>Why does this live demo use Sandbox Mode?</summary>
            <p>
              The full API runs on .NET 10, SQL Server 2022, and SFTP. This web app runs a local SHA-256 copy so you can test each rule fast.
            </p>
          </details>
          <details>
            <summary>How are MOVEit and ESB terms scoped?</summary>
            <p>
              ReconBank uses MFT patterns from primitives, not MOVEit. The router uses EIP patterns from primitives, not a named ESB.
            </p>
          </details>
        </section>
      </main>

      <footer>
        <div className="shell footer-grid">
          <div>
            <h3>Saad (Jake) Lamkadam</h3>
            <p>Gzira, Malta. C# / .NET, SQL Server, React, TypeScript.</p>
          </div>
          <div>
            <h3>Verified Links</h3>
            <a href="https://github.com/SaadLamkadam/ledgerforge-banking-integration">GitHub Repo</a>
            <a href="https://saadlamkadam.vercel.app">Portfolio</a>
          </div>
          <div>
            <h3>Privacy &amp; Accessibility</h3>
            <p>Privacy Policy, Cookie Policy, and Accessibility Statement: Synthetic data only. Zero cookies placed.</p>
            <button type="button" className="btn btn-ghost" onClick={() => setConsentOn((v) => !v)}>
              Privacy settings: {consentOn ? 'Consent on (local only)' : 'Consent off'}
            </button>
          </div>
        </div>
      </footer>
    </>
  );
}
export default App;
