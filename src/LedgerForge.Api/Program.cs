using LedgerForge.Api.Contracts;
using LedgerForge.Api.Infrastructure;
using LedgerForge.Api.Pages;
using LedgerForge.Api.Services;
using LedgerForge.Api.Services.Recon;
using LedgerForge.Api.Services.Routing;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var provider = (builder.Configuration["DATABASE_PROVIDER"] ?? "sqlserver").Trim().ToLowerInvariant();
var connectionString = builder.Configuration.GetConnectionString("LedgerForge");

var mftRoot = builder.Configuration["MFT_ROOT_DIRECTORY"]
    ?? Path.Combine(Path.GetTempPath(), "ledgerforge-mft");
var mftOptions = new ReconMftOptions { RootDirectory = mftRoot };

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<LedgerMetrics>();
builder.Services.AddSingleton<AuditChainVerifier>();
builder.Services.AddSingleton<LedgerWriteGate>();
builder.Services.AddSingleton<StructuredLogBuffer>();
builder.Services.AddSingleton(mftOptions);
builder.Services.AddSingleton<ISftpPickupClient>(_ => new LocalDirectorySftpPickupClient(mftOptions.RootDirectory));
builder.Services.AddScoped<LedgerPostingService>();
builder.Services.AddScoped<ReconBankService>();
builder.Services.AddScoped<PaymentRoutingService>();
builder.Services.AddScoped<DemoSeedService>();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());
});

if (provider == "sqlite")
{
    builder.Services.AddDbContext<LedgerForgeDbContext>(options =>
        options.UseSqlite(connectionString ?? "Data Source=ledgerforge.local.db"));
}
else
{
    builder.Services.AddDbContext<LedgerForgeDbContext>(options =>
        options.UseSqlServer(connectionString ?? "Server=localhost,1433;Database=LedgerForge;User Id=sa;Password=PLACEHOLDER_ONLY;TrustServerCertificate=True;Encrypt=False"));
}

var app = builder.Build();

app.UseCors();

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    ctx.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; connect-src 'self' http://localhost:* https://localhost:*; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline';";
    await next();
});

static string ResolveCorrelationId(HttpContext ctx)
{
    var header = ctx.Request.Headers["X-Correlation-Id"].ToString().Trim();
    var correlationId = string.IsNullOrEmpty(header) ? Guid.NewGuid().ToString("N") : header;
    ctx.Response.Headers["X-Correlation-Id"] = correlationId;
    return correlationId;
}

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "ledgerforge-banking-integration",
    slice = 1,
    timestampUtc = DateTimeOffset.UtcNow,
}));

app.MapGet("/api/v1/ledger/accounts", async (
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    return await service.ListAccountsAsync(cancellationToken);
});

app.MapGet("/api/v1/ledger/accounts/{accountId:guid}", async (
    Guid accountId,
    HttpContext httpContext,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await service.GetAccountAsync(accountId, corrId, cancellationToken);
});

app.MapPost("/api/v1/ledger/accounts", async (
    CreateAccountRequest request,
    HttpContext httpContext,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await service.CreateAccountAsync(request, corrId, cancellationToken);
});

app.MapGet("/api/v1/ledger/accounts/{accountId:guid}/balance", async (
    Guid accountId,
    HttpContext httpContext,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await service.GetAccountBalanceAsync(accountId, corrId, cancellationToken);
});

app.MapGet("/api/v1/ledger/transactions/{transactionId:guid}", async (
    Guid transactionId,
    HttpContext httpContext,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await service.GetTransactionAsync(transactionId, corrId, cancellationToken);
});

app.MapPost("/api/v1/ledger/transactions", async (
    PostTransactionRequest request,
    HttpContext httpContext,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].ToString();
    return await service.PostTransactionAsync(request, idempotencyKey, corrId, cancellationToken);
});

app.MapGet("/api/v1/ledger/audit", async (
    int? limit,
    LedgerPostingService service,
    CancellationToken cancellationToken) =>
{
    return await service.ListAuditEventsAsync(limit ?? 50, cancellationToken);
});

app.MapGet("/api/v1/ledger/audit/verify", async (
    LedgerForgeDbContext db,
    AuditChainVerifier verifier,
    CancellationToken cancellationToken) =>
{
    var result = await verifier.VerifyAsync(db, cancellationToken);
    return Results.Ok(result);
});

app.MapPost("/api/v1/recon/mft/stage", async (
    StageMftStatementRequest request,
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    return await recon.StageSyntheticFileAsync(request, cancellationToken);
});

app.MapPost("/api/v1/recon/mft/poll", async (
    PollMftRequest? request,
    HttpContext httpContext,
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await recon.PollInboxAsync(request?.FileName, corrId, cancellationToken);
});

app.MapGet("/api/v1/recon/batches", async (
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    return await recon.ListBatchesAsync(cancellationToken);
});

app.MapGet("/api/v1/recon/batches/{batchId:guid}", async (
    Guid batchId,
    HttpContext httpContext,
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await recon.GetBatchAsync(batchId, corrId, cancellationToken);
});

app.MapGet("/api/v1/recon/breaks", async (
    string? status,
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    return await recon.ListBreaksAsync(status, cancellationToken);
});

app.MapPost("/api/v1/recon/breaks/{breakId:guid}/resolve", async (
    Guid breakId,
    ResolveBreakRequest request,
    HttpContext httpContext,
    ReconBankService recon,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await recon.ResolveBreakAsync(breakId, request, corrId, cancellationToken);
});

app.MapPost("/api/v1/routing/sepa", async (
    SepaPaymentInputRequest request,
    HttpContext httpContext,
    PaymentRoutingService router,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await router.RouteSepaAsync(request, corrId, cancellationToken);
});

app.MapPost("/api/v1/routing/card", async (
    CardPaymentInputRequest request,
    HttpContext httpContext,
    PaymentRoutingService router,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await router.RouteCardAsync(request, corrId, cancellationToken);
});

app.MapGet("/api/v1/routing/messages", async (
    PaymentRoutingService router,
    CancellationToken cancellationToken) =>
{
    return await router.ListRoutedMessagesAsync(cancellationToken);
});

app.MapGet("/api/v1/routing/messages/{routingId:guid}", async (
    Guid routingId,
    HttpContext httpContext,
    PaymentRoutingService router,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    return await router.GetRoutedMessageAsync(routingId, corrId, cancellationToken);
});

app.MapGet("/api/v1/routing/fraud-holds", async (
    PaymentRoutingService router,
    CancellationToken cancellationToken) =>
{
    return await router.ListFraudHoldsAsync(cancellationToken);
});

app.MapGet("/api/v1/observability/snapshot", (LedgerMetrics metrics, StructuredLogBuffer logBuffer) =>
    Results.Ok(new
    {
        metrics = metrics.GetSnapshot(),
        recentLogs = logBuffer.GetRecent(50),
        timestampUtc = DateTimeOffset.UtcNow,
    }));

app.MapGet("/", (LedgerMetrics metrics) =>
    Results.Content(HtmlViews.RenderOpsConsolePage(metrics.GetSnapshot()), "text/html; charset=utf-8"));

app.MapGet("/robots.txt", () =>
    Results.Content("User-agent: *\nAllow: /\n", "text/plain; charset=utf-8"));

app.MapGet("/sitemap.xml", () =>
    Results.Content(
        "<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"><url><loc>http://localhost:5000/</loc></url></urlset>",
        "application/xml; charset=utf-8"));

app.MapPost("/api/v1/demo/seed", async (
    HttpContext httpContext,
    DemoSeedService seeder,
    CancellationToken cancellationToken) =>
{
    var corrId = ResolveCorrelationId(httpContext);
    var result = await seeder.SeedAsync(corrId, cancellationToken);
    return Results.Ok(result);
});

app.MapGet("/mentoring", () => Results.Content(HtmlViews.RenderMentoringPage(), "text/html; charset=utf-8"));

app.MapGet("/observability", (LedgerMetrics metrics, StructuredLogBuffer logBuffer) =>
    Results.Content(HtmlViews.RenderObservabilityPage(metrics.GetSnapshot(), logBuffer.GetRecent(25)), "text/html; charset=utf-8"));

app.Run();

public partial class Program
{
}
