using Microsoft.AspNetCore.Mvc;

namespace LedgerForge.Api.Domain;

public static class LedgerErrors
{
    public const string UnbalancedPosting = "LF-1001";
    public const string InsufficientPostingLegs = "LF-1002";
    public const string InvalidMonetaryAmount = "LF-1003";
    public const string CurrencyMismatch = "LF-1004";
    public const string AccountNotFound = "LF-1005";
    public const string MissingIdempotencyKey = "LF-1006";
    public const string IdempotencyPayloadMismatch = "LF-1007";
    public const string NonUtcTimestamp = "LF-1008";
    public const string ImmutableLedgerViolation = "LF-1009";
    public const string DuplicateAccountCode = "LF-1010";
    public const string InvalidAccountRequest = "LF-1011";
    public const string TransactionNotFound = "LF-1012";

    public const string ReconChecksumMismatch = "LF-2001";
    public const string ReconMalformedStatement = "LF-2002";
    public const string ReconPickupExhausted = "LF-2003";
    public const string ReconDuplicateFile = "LF-2004";
    public const string ReconBreakNotFound = "LF-2005";

    public const string InvalidSepaPayload = "LF-3001";
    public const string InvalidCardPayload = "LF-3002";
    public const string RoutingMessageConflict = "LF-3003";

    public static IResult ToProblem(
        int statusCode,
        string errorCode,
        string title,
        string detail,
        string correlationId)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://ledgerforge.local/errors/{errorCode.ToLowerInvariant()}",
            Title = title,
            Status = statusCode,
            Detail = detail,
        };
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["correlationId"] = correlationId;

        return Results.Problem(
            title: problem.Title,
            detail: problem.Detail,
            statusCode: statusCode,
            type: problem.Type,
            extensions: problem.Extensions);
    }
}
