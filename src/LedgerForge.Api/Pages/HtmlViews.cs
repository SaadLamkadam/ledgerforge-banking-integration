using System.Text;
using LedgerForge.Api.Services;

namespace LedgerForge.Api.Pages;

public static class HtmlViews
{
    private const string SharedCss = """
        body { font-family: system-ui, -apple-system, sans-serif; max-width: 820px; margin: 2.5rem auto; padding: 0 1.25rem; color: #0a0a0a; background: #fbfbf9; line-height: 1.6; }
        h1 { font-size: 2rem; margin-bottom: 0.25rem; letter-spacing: -0.02em; }
        h2 { margin-top: 2rem; font-size: 1.25rem; border-bottom: 1px solid #d4d4d0; padding-bottom: 0.35rem; }
        table { width: 100%; border-collapse: collapse; margin-top: 0.75rem; }
        th, td { text-align: left; padding: 0.6rem; border-bottom: 1px solid #d4d4d0; font-size: 0.95rem; }
        code { background: #eeeeea; padding: 0.1rem 0.35rem; font-size: 0.9em; }
        .note { border-left: 3px solid #0a0a0a; padding: 0.5rem 1rem; background: #f2f2ee; margin: 1rem 0; }
        a { color: #0057ff; }
        """;

    public static string RenderMentoringPage() => $$"""
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8" /><title>LedgerForge Mentoring Guide</title><style>{{SharedCss}}</style></head>
        <body>
          <h1>LedgerForge Mentoring Guide</h1>
          <p class="note">Honest framing: Slice 2 (ReconBank) demonstrates managed file transfer (MFT) patterns built from primitives, not MOVEit product experience. Slice 3 demonstrates enterprise integration patterns (EIP) built from primitives, not a named ESB product.</p>
          <h2>Core Banking Invariants in Slice 1</h2>
          <ul>
            <li>Use <code>decimal(19,4)</code> for money. Never use binary floating point types such as <code>double</code> or <code>float</code>.</li>
            <li>Enforce balanced-or-rejected postings atomically inside a single database transaction.</li>
            <li>Require <code>Idempotency-Key</code> with SHA-256 request payload hashing to separate safe replays from payload tampering.</li>
            <li>Persist all timestamps in explicit UTC (offset <code>+00:00</code>) and record append-only SHA-256 hash-chained audit events.</li>
            <li>Return stable error codes (<code>LF-1001</code> to <code>LF-1010</code>) using RFC 7807 <code>application/problem+json</code>.</li>
          </ul>
          <h2>3-Slice Roadmap</h2>
          <p>Slice 1: LedgerForge (current MVP). Slice 2: ReconBank statement reconciliation and MFT primitives. Slice 3: Canonical payment routing with SEPA-style and card-style adapters.</p>
          <p><a href="/observability">Open Observability Page</a></p>
        </body>
        </html>
        """;

    public static string RenderObservabilityPage(LedgerMetricsSnapshot snapshot)
    {
        var sb = new StringBuilder();
        foreach (var (code, count) in snapshot.RejectionsByErrorCode)
        {
            sb.Append($"<tr><td><code>{code}</code></td><td>{count}</td></tr>");
        }
        var rejectionsHtml = sb.Length > 0
            ? sb.ToString()
            : "<tr><td colspan=\"2\">No rejections recorded in this process lifetime.</td></tr>";

        return $$"""
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8" /><title>LedgerForge Observability</title><style>{{SharedCss}}</style></head>
        <body>
          <h1>LedgerForge Observability</h1>
          <p class="note">Synthetic data only. Slice 1 live counters for accounts, balanced postings, idempotency replays, and stable LF error rejections.</p>
          <table>
            <thead><tr><th>Metric</th><th>Value</th></tr></thead>
            <tbody>
              <tr><td>Accounts Created</td><td>{{snapshot.AccountsCreated}}</td></tr>
              <tr><td>Transactions Posted</td><td>{{snapshot.TransactionsPosted}}</td></tr>
              <tr><td>Idempotency Replays</td><td>{{snapshot.IdempotencyReplays}}</td></tr>
            </tbody>
          </table>
          <h2>Rejections by Error Code</h2>
          <table>
            <thead><tr><th>Error Code</th><th>Count</th></tr></thead>
            <tbody>{{rejectionsHtml}}</tbody>
          </table>
          <p><a href="/api/v1/ledger/audit/verify">Verify Audit Hash Chain (JSON)</a> | <a href="/mentoring">Mentoring Guide</a></p>
        </body>
        </html>
        """;
    }
}
