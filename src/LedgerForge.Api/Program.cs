var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", slice = 1 }));
app.MapPost("/api/v1/ledger/accounts", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
app.MapGet("/api/v1/ledger/accounts/{accountId:guid}/balance", (Guid _) => Results.StatusCode(StatusCodes.Status501NotImplemented));
app.MapPost("/api/v1/ledger/transactions", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
app.MapGet("/api/v1/ledger/audit/verify", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
app.MapGet("/mentoring", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
app.MapGet("/observability", () => Results.StatusCode(StatusCodes.Status501NotImplemented));

app.Run();

public partial class Program
{
}
