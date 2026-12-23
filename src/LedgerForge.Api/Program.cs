using LedgerForge.Api.Contracts;
using LedgerForge.Api.Infrastructure;
using LedgerForge.Api.Pages;
using LedgerForge.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var provider = (builder.Configuration["DATABASE_PROVIDER"] ?? "sqlserver").Trim().ToLowerInvariant();
var connectionString = builder.Configuration.GetConnectionString("LedgerForge");

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<LedgerMetrics>();
builder.Services.AddSingleton<AuditChainVerifier>();
builder.Services.AddSingleton<LedgerWriteGate>();
builder.Services.AddScoped<LedgerPostingService>();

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

app.MapGet("/mentoring", () => Results.Content(HtmlViews.RenderMentoringPage(), "text/html; charset=utf-8"));

app.MapGet("/observability", (LedgerMetrics metrics) =>
    Results.Content(HtmlViews.RenderObservabilityPage(metrics.GetSnapshot()), "text/html; charset=utf-8"));

app.Run();

public partial class Program
{
}
