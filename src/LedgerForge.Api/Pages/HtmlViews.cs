using System.Text;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Services;

namespace LedgerForge.Api.Pages;

public static class HtmlViews
{
    private const string SharedHeadExtras = """
        <meta name="viewport" content="width=device-width, initial-scale=1" />
        <meta name="referrer" content="strict-origin-when-cross-origin" />
        <link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Crect width='32' height='32' fill='%230a0a0a'/%3E%3Cpath d='M8 22L16 8l8 14H8z' fill='%230057ff'/%3E%3C/svg%3E" />
        """;

    private const string SharedCss = """
        @font-face { font-family: "Archivo"; src: local("Archivo"), local("Helvetica Neue"); font-display: swap; }
        :root {
          --bg: #fbfbf9; --surface: #fbfbf9; --card: #fbfbf9; --ink: #0a0a0a; --muted: #5c5c5c; --border: #5c5c5c;
          --accent: #0057ff; --accent-ink: #fbfbf9;
          --color-success: #0057ff; --color-warning: #5c5c5c; --color-error: #0a0a0a; --color-info: #0057ff;
          --font-sans: "Archivo", -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
          --font-mono: "IBM Plex Mono", ui-monospace, SFMono-Regular, Menlo, monospace;
          --radius: 2px; --space-sm: 48px; --space-md: 80px; --space-lg: 112px;
        }
        @media (prefers-color-scheme: dark) {
          :root:not([data-theme="light"]) {
            --bg: #12100d; --surface: #1b1814; --ink: #f2efe8; --muted: #b9b1a3; --border: #b9b1a3;
            --accent: #4d8dff; --accent-ink: #12100d;
          }
        }
        html[data-theme="dark"] {
          --bg: #12100d; --surface: #1b1814; --ink: #f2efe8; --muted: #b9b1a3; --border: #b9b1a3;
          --accent: #4d8dff; --accent-ink: #12100d;
        }
        * { box-sizing: border-box; }
        html { font-size: 17px; scroll-behavior: smooth; }
        body { margin: 0; font-family: var(--font-sans); background: var(--bg); color: var(--ink); line-height: 1.55; -webkit-font-smoothing: antialiased; }
        .skip-link { position: absolute; left: -9999px; top: 0; background: var(--accent); color: var(--accent-ink); padding: 0.65rem 1rem; font-weight: 600; z-index: 50; }
        .skip-link:focus { left: 1rem; top: 1rem; }
        :focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
        .shell { max-width: 72rem; margin: 0 auto; padding: 0 1.25rem; }
        header.site-header { border-bottom: 1px solid var(--border); background: var(--bg); }
        .header-inner { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 1rem; padding: 0.85rem 0; }
        .brand { display: inline-flex; align-items: center; gap: 0.5rem; min-height: 44px; font-family: var(--font-mono); font-size: 0.9rem; font-weight: 600; color: var(--ink); text-decoration: none; }
        nav ul { display: flex; flex-wrap: wrap; gap: 0.5rem; list-style: none; margin: 0; padding: 0; }
        nav a, nav button { display: inline-flex; align-items: center; min-height: 44px; min-width: 44px; padding: 0.25rem 0.65rem; color: var(--ink); text-decoration: none; font-size: 0.92rem; font-weight: 500; background: transparent; border: 1px solid transparent; cursor: pointer; font-family: var(--font-sans); }
        nav a:hover, nav button:hover { text-decoration: underline; }
        h1 { margin: 0 0 0.75rem; font-size: clamp(2.4rem, 5vw, 4.2rem); line-height: 1.04; letter-spacing: -0.025em; }
        h2 { margin: 0 0 0.5rem; font-size: clamp(1.6rem, 3vw, 2.3rem); line-height: 1.15; letter-spacing: -0.015em; }
        h3 { margin: 0 0 0.35rem; font-size: 1.2rem; }
        p { margin: 0 0 1rem; max-width: 60ch; color: var(--muted); }
        section { padding: var(--space-md) 0; border-bottom: 1px solid var(--border); }
        section.sm { padding: var(--space-sm) 0; }
        .hero { display: grid; grid-template-columns: minmax(0, 1.5fr) minmax(0, 0.9fr); gap: 2rem; align-items: start; }
        .alt-row { display: grid; grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr); gap: 1.75rem; align-items: start; }
        @media (max-width: 780px) { .hero, .alt-row { grid-template-columns: 1fr; } }
        .panel { border: 1px solid var(--border); border-radius: var(--radius); padding: 1.25rem; background: var(--bg); }
        .note { border-left: 3px solid var(--accent); padding: 0.75rem 1rem; background: var(--surface); color: var(--ink); margin: 1rem 0; max-width: 65ch; font-size: 0.94rem; }
        .actions { display: flex; flex-wrap: wrap; gap: 0.65rem; margin-top: 1rem; }
        .btn { display: inline-flex; align-items: center; justify-content: center; min-height: 44px; min-width: 44px; padding: 0.55rem 1rem; border-radius: var(--radius); font-family: var(--font-sans); font-size: 0.92rem; font-weight: 600; cursor: pointer; text-decoration: none; border: 1px solid var(--border); background: var(--bg); color: var(--ink); }
        .btn-primary { background: var(--accent); color: var(--accent-ink); border-color: var(--accent); }
        .kpi-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0.75rem; margin-top: 0.75rem; }
        .kpi-num { font-family: var(--font-mono); font-variant-numeric: tabular-nums; font-size: 1.65rem; font-weight: 600; color: var(--ink); }
        .kpi-label { font-size: 0.8rem; color: var(--muted); display: block; }
        .form-row { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.75rem; margin-bottom: 0.75rem; }
        @media (max-width: 640px) { .form-row { grid-template-columns: 1fr; } }
        label { display: block; font-size: 0.85rem; font-weight: 600; margin-bottom: 0.25rem; color: var(--ink); }
        input, select, textarea { width: 100%; min-height: 44px; padding: 0.45rem 0.65rem; border: 1px solid var(--border); border-radius: var(--radius); background: var(--bg); color: var(--ink); font-family: var(--font-mono); font-size: 0.88rem; }
        table { width: 100%; border-collapse: collapse; margin-top: 0.75rem; }
        caption { text-align: left; color: var(--muted); font-size: 0.85rem; padding-bottom: 0.4rem; }
        th, td { text-align: left; padding: 0.65rem; border-bottom: 1px solid var(--border); font-size: 0.88rem; }
        th { font-family: var(--font-mono); font-size: 0.8rem; color: var(--muted); }
        code { background: var(--surface); padding: 0.1rem 0.35rem; font-family: var(--font-mono); font-size: 0.88em; color: var(--ink); }
        pre { margin: 0.75rem 0 0; padding: 0.9rem; border: 1px solid var(--border); background: var(--surface); color: var(--ink); font-family: var(--font-mono); font-size: 0.82rem; white-space: pre-wrap; word-break: break-word; }
        details { border: 1px solid var(--border); padding: 0.5rem 1rem; margin-bottom: 0.65rem; }
        summary { min-height: 44px; display: flex; align-items: center; max-width: 65ch; cursor: pointer; font-weight: 600; }
        footer { padding: 1.5rem 0 2.5rem; font-size: 0.85rem; color: var(--muted); border-top: 1px solid var(--border); }
        footer a { color: var(--ink); min-height: 44px; display: inline-flex; align-items: center; margin-right: 1rem; }
        @media (prefers-reduced-motion: reduce) { html { scroll-behavior: auto; } }
        """;

    public static string RenderOpsConsolePage(LedgerMetricsSnapshot snapshot)
    {
        const string jsonLd = """
            {"@context":"https://schema.org","@type":"WebApplication","name":"LedgerForge Ops Console","description":"Interactive three-slice banking integration console for ASP.NET Core, SQL Server 2022, ReconBank MFT primitives, and EIP payment routing.","applicationCategory":"DeveloperApplication","operatingSystem":"Cross-platform"}
            """;

        return $$"""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          {{SharedHeadExtras}}
          <title>LedgerForge Ops Console | Banking Integration Reference</title>
          <meta name="description" content="Embedded ASP.NET Core banking console: double-entry ledger, ReconBank MFT primitives, and EIP canonical payment routing." />
          <link rel="canonical" href="http://localhost:5000/" />
          <meta property="og:type" content="website" />
          <meta property="og:title" content="LedgerForge Ops Console" />
          <meta property="og:description" content="Three-slice banking integration reference in C# ASP.NET Core, SQL Server 2022, and EF Core." />
          <script type="application/ld+json">{{jsonLd}}</script>
          <style>{{SharedCss}}</style>
        </head>
        <body>
          <a href="#main" class="skip-link">Skip to main content</a>
          <header class="site-header">
            <div class="shell header-inner">
              <a href="/" class="brand">LEDGERFORGE.OPS</a>
              <nav aria-label="Primary">
                <ul>
                  <li><a href="/">Console</a></li>
                  <li><a href="/observability">Observability</a></li>
                  <li><a href="/mentoring">Mentoring</a></li>
                  <li><button type="button" id="theme-btn">Theme: Auto</button></li>
                </ul>
              </nav>
            </div>
          </header>

          <main id="main" class="shell">
            <section class="hero sm" aria-labelledby="hero-h">
              <div>
                <h1 id="hero-h">LedgerForge Ops Console</h1>
                <p>Interactive banking integration console running directly against live ASP.NET Core endpoints. Synthetic data only, zero secrets, zero em-dashes.</p>
                <p class="note"><strong>Honest Boundaries:</strong> Slice 2 (ReconBank) uses MFT patterns built from primitives, not MOVEit product experience. Slice 3 uses EIP routing patterns built from primitives, not a named ESB product.</p>
                <div class="actions">
                  <button type="button" class="btn btn-primary" id="btn-seed">Load Synthetic Demo Data</button>
                  <button type="button" class="btn" id="btn-verify">Verify SHA-256 Audit Chain</button>
                </div>
              </div>
              <aside class="panel" aria-label="Live process counters">
                <span class="kpi-label">Live Process Counters</span>
                <div class="kpi-grid">
                  <div><span class="kpi-num" id="kpi-accounts">{{snapshot.AccountsCreated}}</span><span class="kpi-label">Accounts</span></div>
                  <div><span class="kpi-num" id="kpi-tx">{{snapshot.TransactionsPosted}}</span><span class="kpi-label">Postings</span></div>
                  <div><span class="kpi-num" id="kpi-recon">{{snapshot.ReconBatchesCompleted}}</span><span class="kpi-label">MFT Batches</span></div>
                </div>
                <div id="live-status" class="note" role="status" aria-live="polite">Ready. Click Load Synthetic Demo Data or run any slice action below.</div>
              </aside>
            </section>

            <section aria-labelledby="s1-h">
              <div class="alt-row">
                <div>
                  <h2 id="s1-h">Slice 1: Double-Entry Ledger</h2>
                  <p>Post balanced <code>decimal(19,4)</code> entries with required <code>Idempotency-Key</code> and explicit UTC timestamps via <code>POST /api/v1/ledger/transactions</code>.</p>
                </div>
                <div class="panel">
                  <div class="actions">
                    <button type="button" class="btn btn-primary" id="btn-list-accounts">List Accounts</button>
                    <button type="button" class="btn" id="btn-post-balanced">Post Balanced 50.00 EUR</button>
                    <button type="button" class="btn" id="btn-post-unbalanced">Test LF-1001 Unbalanced</button>
                  </div>
                </div>
              </div>
            </section>

            <section aria-labelledby="s2-h">
              <div class="alt-row">
                <div>
                  <h2 id="s2-h">Slice 2: ReconBank MFT Lane</h2>
                  <p>Stage and poll synthetic CSV statements via <code>POST /api/v1/recon/mft/stage</code> and <code>POST /api/v1/recon/mft/poll</code>. Tampered files are quarantined to dead-letter with <code>.reason.json</code> (<code>LF-2001</code>).</p>
                </div>
                <div class="panel">
                  <div class="actions">
                    <button type="button" class="btn btn-primary" id="btn-mft-valid">Stage &amp; Poll Valid CSV</button>
                    <button type="button" class="btn" id="btn-mft-tamper">Test LF-2001 Tampered SHA-256</button>
                    <button type="button" class="btn" id="btn-list-breaks">List Open Breaks</button>
                  </div>
                </div>
              </div>
            </section>

            <section aria-labelledby="s3-h">
              <div class="alt-row">
                <div>
                  <h2 id="s3-h">Slice 3: EIP Payment Routing</h2>
                  <p>Route SEPA-style and card-style payloads via <code>POST /api/v1/routing/sepa</code> and <code>POST /api/v1/routing/card</code>. Unmasked full PANs are rejected at the adapter boundary (<code>LF-3002</code>).</p>
                </div>
                <div class="panel">
                  <div class="actions">
                    <button type="button" class="btn btn-primary" id="btn-route-sepa">Route SEPA Credit</button>
                    <button type="button" class="btn" id="btn-route-fraud">Trigger Fraud Hold</button>
                    <button type="button" class="btn" id="btn-route-pan">Test LF-3002 Unmasked PAN</button>
                  </div>
                </div>
              </div>
            </section>

            <section aria-labelledby="resp-h">
              <h2 id="resp-h">Live JSON / RFC 7807 Receipt Inspector</h2>
              <p>Shows the exact HTTP status code, correlation ID, and JSON payload returned by ASP.NET Core.</p>
              <pre id="response-box" aria-live="polite">No action executed yet.</pre>
            </section>

            <section aria-labelledby="faq-h" class="sm">
              <h2 id="faq-h">Architecture FAQ</h2>
              <details>
                <summary>Does this console use real banking data or vendor ESB/MFT products?</summary>
                <p>No. All data is synthetic. Slice 2 uses MFT patterns built from primitives (not MOVEit product experience) and Slice 3 uses EIP patterns built from primitives (not a named ESB product).</p>
              </details>
            </section>
          </main>

          <footer>
            <div class="shell">
              <p>Privacy Policy, Cookie Policy, and Accessibility Statement: Synthetic data only. Zero tracking cookies placed.</p>
              <div>
                <a href="/observability">Observability</a>
                <a href="/mentoring">Mentoring Guide</a>
                <a href="/api/v1/ledger/audit/verify">Audit Verify JSON</a>
              </div>
            </div>
          </footer>

          <script>
            const box = document.getElementById('response-box');
            const status = document.getElementById('live-status');
            async function callApi(label, method, url, body, headers) {
              status.textContent = 'Running: ' + label;
              try {
                const res = await fetch(url, {
                  method,
                  headers: Object.assign({ 'Content-Type': 'application/json' }, headers || {}),
                  body: body ? JSON.stringify(body) : undefined
                });
                const text = await res.text();
                let formatted = text;
                try { formatted = JSON.stringify(JSON.parse(text), null, 2); } catch {}
                box.textContent = method + ' ' + url + ' -> HTTP ' + res.status + '\n' + formatted;
                status.textContent = label + ' completed (HTTP ' + res.status + ').';
                refreshCounters();
              } catch (e) {
                box.textContent = 'Error: ' + e.message;
                status.textContent = 'Request failed: ' + e.message;
              }
            }
            async function refreshCounters() {
              try {
                const res = await fetch('/api/v1/observability/snapshot');
                if (!res.ok) return;
                const d = await res.json();
                document.getElementById('kpi-accounts').textContent = d.metrics.accountsCreated;
                document.getElementById('kpi-tx').textContent = d.metrics.transactionsPosted;
                document.getElementById('kpi-recon').textContent = d.metrics.reconBatchesCompleted;
              } catch {}
            }
            document.getElementById('btn-seed').addEventListener('click', () => callApi('Demo seed', 'POST', '/api/v1/demo/seed'));
            document.getElementById('btn-verify').addEventListener('click', () => callApi('Audit verify', 'GET', '/api/v1/ledger/audit/verify'));
            document.getElementById('btn-list-accounts').addEventListener('click', () => callApi('List accounts', 'GET', '/api/v1/ledger/accounts'));
            document.getElementById('btn-list-breaks').addEventListener('click', () => callApi('List breaks', 'GET', '/api/v1/recon/breaks?status=Open'));
            document.getElementById('btn-post-balanced').addEventListener('click', async () => {
              const accRes = await fetch('/api/v1/ledger/accounts');
              const accs = await accRes.json();
              if (!Array.isArray(accs) || accs.length < 2) {
                await callApi('Demo seed', 'POST', '/api/v1/demo/seed');
              }
              const list = await (await fetch('/api/v1/ledger/accounts')).json();
              const d = list.find(x => x.code === 'MT-CASH-EUR') || list[0];
              const c = list.find(x => x.code === 'MT-SETTLE-EUR') || list[1];
              callApi('Balanced posting', 'POST', '/api/v1/ledger/transactions', {
                reference: 'UI-BAL-' + Date.now(),
                description: 'Balanced posting from embedded ops console',
                currency: 'EUR',
                valueDateUtc: new Date().toISOString(),
                legs: [
                  { accountId: d.accountId, direction: 1, amount: 50.0000 },
                  { accountId: c.accountId, direction: 2, amount: 50.0000 }
                ]
              }, { 'Idempotency-Key': 'ui-' + Date.now() });
            });
            document.getElementById('btn-post-unbalanced').addEventListener('click', () => {
              callApi('Unbalanced LF-1001', 'POST', '/api/v1/ledger/transactions', {
                reference: 'UI-UNB-' + Date.now(),
                description: 'Intentional unbalanced rejection test',
                currency: 'EUR',
                valueDateUtc: new Date().toISOString(),
                legs: [
                  { accountId: '00000000-0000-0000-0000-000000000001', direction: 1, amount: 100.0000 },
                  { accountId: '00000000-0000-0000-0000-000000000002', direction: 2, amount: 99.0000 }
                ]
              }, { 'Idempotency-Key': 'ui-unb-' + Date.now() });
            });
            document.getElementById('btn-mft-valid').addEventListener('click', async () => {
              const name = 'console-' + Date.now() + '.csv';
              const csv = 'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\nDEMO-SEPA-001,MT-CASH-EUR,Debit,1250.0000,EUR,2026-12-23T12:00:00Z\n';
              await callApi('Stage MFT CSV', 'POST', '/api/v1/recon/mft/stage', { fileName: name, csvContent: csv });
              await callApi('Poll MFT CSV', 'POST', '/api/v1/recon/mft/poll', { fileName: name });
            });
            document.getElementById('btn-mft-tamper').addEventListener('click', async () => {
              const name = 'tampered-' + Date.now() + '.csv';
              const csv = 'ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\nBAD,MT-CASH-EUR,Debit,1.0000,EUR,2026-12-23T12:00:00Z\n';
              await callApi('Stage tampered CSV', 'POST', '/api/v1/recon/mft/stage', { fileName: name, csvContent: csv, overrideSha256: 'a'.repeat(64) });
              await callApi('Poll tampered CSV', 'POST', '/api/v1/recon/mft/poll', { fileName: name });
            });
            document.getElementById('btn-route-sepa').addEventListener('click', () => callApi('Route SEPA', 'POST', '/api/v1/routing/sepa', {
              msgId: 'UI-SEPA-' + Date.now(), endToEndId: 'E2E-UI-1', instdAmt: 75.5000, currency: 'EUR',
              reqdExctnDtUtc: new Date().toISOString(), debtorIban: 'MT84MALT011000012345MTLCAST001S',
              creditorIban: 'DE89370400440532013000', debtorLedgerAccountCode: 'MT-CASH-EUR',
              creditorLedgerAccountCode: 'MT-SETTLE-EUR', remittanceInfo: 'Console SEPA test'
            }));
            document.getElementById('btn-route-fraud').addEventListener('click', () => callApi('Fraud Hold', 'POST', '/api/v1/routing/sepa', {
              msgId: 'UI-FH-' + Date.now(), endToEndId: 'E2E-FH-1', instdAmt: 18500.0000, currency: 'EUR',
              reqdExctnDtUtc: new Date().toISOString(), debtorIban: 'MT84MALT011000012345MTLCAST001S',
              creditorIban: 'DE89370400440532013000', debtorLedgerAccountCode: 'MT-CASH-EUR',
              creditorLedgerAccountCode: 'MT-SETTLE-EUR', remittanceInfo: 'Console fraud threshold test'
            }));
            document.getElementById('btn-route-pan').addEventListener('click', () => callApi('Card PAN Block LF-3002', 'POST', '/api/v1/routing/card', {
              retrievalReferenceNumber: 'RRN-' + Date.now(), stan: '123456', authCode: 'TEST01',
              decimalAmount: 25.0000, currency: 'EUR', captureTimestampUtc: new Date().toISOString(),
              maskedPanToken: '4111111111111111', merchantCountryIso2: 'MT', issuerCountryIso2: 'MT',
              mcc: '5411', threeDsAuthenticated: true, merchantSettlementAccountCode: 'MT-MERCH-EUR',
              cardSchemeClearingAccountCode: 'MT-CARDS-EUR'
            }));
            const tb = document.getElementById('theme-btn');
            const modes = ['auto', 'dark', 'light']; let mi = 0;
            tb.addEventListener('click', () => {
              mi = (mi + 1) % modes.length;
              const m = modes[mi];
              if (m === 'auto') document.documentElement.removeAttribute('data-theme');
              else document.documentElement.setAttribute('data-theme', m);
              tb.textContent = 'Theme: ' + m.charAt(0).toUpperCase() + m.slice(1);
            });
          </script>
        </body>
        </html>
        """;
    }

    public static string RenderMentoringPage() => $$"""
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8" />{{SharedHeadExtras}}<title>LedgerForge Mentoring Guide</title><style>{{SharedCss}}</style></head>
        <body>
          <a href="#main" class="skip-link">Skip to main content</a>
          <header class="site-header"><div class="shell header-inner"><a href="/" class="brand">LEDGERFORGE.OPS</a><nav aria-label="Primary"><ul><li><a href="/">Console</a></li><li><a href="/observability">Observability</a></li><li><a href="/mentoring">Mentoring</a></li></ul></nav></div></header>
          <main id="main" class="shell">
          <section class="sm">
          <h1>LedgerForge Mentoring Guide</h1>
          <p class="note">Honest framing: Slice 2 (ReconBank) demonstrates managed file transfer (MFT) patterns built from primitives, not MOVEit product experience. Slice 3 demonstrates enterprise integration patterns (EIP) built from primitives, not a named ESB product.</p>
          <h2>Core Banking Invariants (All 3 Slices)</h2>
          <ul>
            <li>Use <code>decimal(19,4)</code> for money. Never use binary floating point types such as <code>double</code> or <code>float</code>.</li>
            <li>Enforce balanced-or-rejected postings atomically inside a single database transaction with <code>IsolationLevel.Serializable</code> on SQL Server.</li>
            <li>Require <code>Idempotency-Key</code> with canonical SHA-256 request payload hashing to separate safe replays from payload tampering.</li>
            <li>Verify SHA-256 checksums before parsing any inbound statement file; quarantine tampered or malformed files with a <code>.reason.json</code> file.</li>
            <li>Reject unmasked card PANs at the adapter boundary (<code>LF-3002</code>) and route high-risk messages to Fraud Hold before touching the ledger.</li>
            <li>Persist all timestamps in explicit UTC (offset <code>+00:00</code>) and record append-only SHA-256 hash-chained audit events.</li>
          </ul>
          </section>
          </main>
        </body>
        </html>
        """;

    public static string RenderObservabilityPage(
        LedgerMetricsSnapshot snapshot,
        IReadOnlyList<StructuredLogEntry>? recentLogs = null)
    {
        var sb = new StringBuilder();
        foreach (var (code, count) in snapshot.RejectionsByErrorCode)
        {
            sb.Append($"<tr><td><code>{code}</code></td><td>{count}</td></tr>");
        }
        var rejectionsHtml = sb.Length > 0
            ? sb.ToString()
            : "<tr><td colspan=\"2\">No rejections recorded in this process lifetime.</td></tr>";

        var logSb = new StringBuilder();
        if (recentLogs is { Count: > 0 })
        {
            foreach (var l in recentLogs)
            {
                logSb.Append($"<tr><td>{l.TimestampUtc:O}</td><td><code>{l.CorrelationId}</code></td><td>{l.Channel}</td><td>{l.Destination}</td><td>{l.RuleMatched}</td><td>{l.DurationMs} ms</td></tr>");
            }
        }
        var logsHtml = logSb.Length > 0
            ? logSb.ToString()
            : "<tr><td colspan=\"6\">No routing events recorded yet in this process lifetime.</td></tr>";

        return $$"""
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8" />{{SharedHeadExtras}}<title>LedgerForge Observability</title><style>{{SharedCss}}</style></head>
        <body>
          <a href="#main" class="skip-link">Skip to main content</a>
          <header class="site-header"><div class="shell header-inner"><a href="/" class="brand">LEDGERFORGE.OPS</a><nav aria-label="Primary"><ul><li><a href="/">Console</a></li><li><a href="/observability">Observability</a></li><li><a href="/mentoring">Mentoring</a></li></ul></nav></div></header>
          <main id="main" class="shell">
          <section class="sm">
          <h1>LedgerForge Observability</h1>
          <p class="note">Synthetic data only. MFT patterns built from primitives (not MOVEit product experience). EIP routing built from primitives (not a named ESB product).</p>
          <table>
            <caption>Live counters across Slices 1 to 3.</caption>
            <thead><tr><th scope="col">Slice</th><th scope="col">Metric</th><th scope="col">Value</th></tr></thead>
            <tbody>
              <tr><td>Slice 1 (Ledger)</td><td>Accounts Created</td><td>{{snapshot.AccountsCreated}}</td></tr>
              <tr><td>Slice 1 (Ledger)</td><td>Transactions Posted</td><td>{{snapshot.TransactionsPosted}}</td></tr>
              <tr><td>Slice 1/3 (Idempotency)</td><td>Idempotency Replays</td><td>{{snapshot.IdempotencyReplays}}</td></tr>
              <tr><td>Slice 2 (ReconBank MFT)</td><td>Batches Completed</td><td>{{snapshot.ReconBatchesCompleted}}</td></tr>
              <tr><td>Slice 2 (ReconBank MFT)</td><td>Batches Dead-Lettered</td><td>{{snapshot.ReconDeadLettered}}</td></tr>
              <tr><td>Slice 2 (ReconBank MFT)</td><td>Breaks Opened</td><td>{{snapshot.ReconBreaksOpened}}</td></tr>
              <tr><td>Slice 3 (EIP Router)</td><td>Routed to Ledger</td><td>{{snapshot.RoutedToLedger}}</td></tr>
              <tr><td>Slice 3 (EIP Router)</td><td>Routed to Fraud Hold</td><td>{{snapshot.RoutedToFraudHold}}</td></tr>
              <tr><td>Slice 3 (EIP Router)</td><td>Routed to Breaks Queue</td><td>{{snapshot.RoutedToBreaks}}</td></tr>
            </tbody>
          </table>
          <h2>Structured Correlation Logs</h2>
          <table>
            <caption>Recent routing decisions with correlation IDs.</caption>
            <thead><tr><th scope="col">UTC Timestamp</th><th scope="col">Correlation ID</th><th scope="col">Channel</th><th scope="col">Destination</th><th scope="col">Rule</th><th scope="col">Latency</th></tr></thead>
            <tbody>{{logsHtml}}</tbody>
          </table>
          <h2>Rejections by Error Code</h2>
          <table>
            <caption>RFC 7807 rejection counters.</caption>
            <thead><tr><th scope="col">Error Code</th><th scope="col">Count</th></tr></thead>
            <tbody>{{rejectionsHtml}}</tbody>
          </table>
          </section>
          </main>
        </body>
        </html>
        """;
    }
}
