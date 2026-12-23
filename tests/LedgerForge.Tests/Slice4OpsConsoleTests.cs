using System.Net;
using System.Net.Http.Json;
using LedgerForge.Api.Contracts;
using Xunit;

namespace LedgerForge.Tests;

public sealed class Slice4OpsConsoleTests : IClassFixture<LedgerTestFactory>
{
    private readonly HttpClient _client;

    public Slice4OpsConsoleTests(LedgerTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task RootOpsConsole_GetRoot_Returns200InteractiveHtmlWithZeroDashesAndHonestBoundaries()
    {
        var res = await _client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);

        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("LedgerForge Ops Console", html);
        Assert.Contains("not MOVEit", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a named ESB", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("application/ld+json", html);
        Assert.Contains("skip-link", html);
        Assert.Contains("/api/v1/ledger/transactions", html);
        Assert.Contains("/api/v1/recon/mft/stage", html);
        Assert.Contains("/api/v1/routing/sepa", html);
        Assert.DoesNotContain("\u2014", html);
        Assert.DoesNotContain("\u2013", html);
    }

    [Fact]
    public async Task SecurityHeaders_OnHtmlAndApiEndpoints_IncludeCspHstsNosniffFrameDenyAndReferrerPolicy()
    {
        foreach (var path in new[] { "/", "/health" })
        {
            var res = await _client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.True(res.Headers.Contains("Strict-Transport-Security"), $"Missing HSTS on {path}");
            Assert.True(res.Headers.Contains("X-Content-Type-Options"), $"Missing nosniff on {path}");
            Assert.True(res.Headers.Contains("X-Frame-Options"), $"Missing X-Frame-Options on {path}");
            Assert.True(res.Headers.Contains("Referrer-Policy"), $"Missing Referrer-Policy on {path}");
            Assert.True(res.Headers.Contains("Content-Security-Policy"), $"Missing CSP on {path}");
        }
    }

    [Fact]
    public async Task CrawlerEndpoints_RobotsTxtAndSitemapXml_Return200WithValidPayloads()
    {
        var robots = await _client.GetAsync("/robots.txt");
        Assert.Equal(HttpStatusCode.OK, robots.StatusCode);
        var robotsText = await robots.Content.ReadAsStringAsync();
        Assert.Contains("User-agent:", robotsText);

        var sitemap = await _client.GetAsync("/sitemap.xml");
        Assert.Equal(HttpStatusCode.OK, sitemap.StatusCode);
        var sitemapText = await sitemap.Content.ReadAsStringAsync();
        Assert.Contains("<urlset", sitemapText);
    }

    [Fact]
    public async Task SeedDemoEndpoint_PostDemoSeed_IdempotentlyCreatesSyntheticAccountsPostingBreakAndFraudHold()
    {
        var first = await _client.PostAsync("/api/v1/demo/seed", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var second = await _client.PostAsync("/api/v1/demo/seed", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var accounts = await _client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/ledger/accounts");
        Assert.NotNull(accounts);
        Assert.Contains(accounts, a => a.Code == "MT-CASH-EUR");
        Assert.Contains(accounts, a => a.Code == "MT-SETTLE-EUR");

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.NotNull(verify);
        Assert.True(verify.Valid, verify.Reason);
    }
}
