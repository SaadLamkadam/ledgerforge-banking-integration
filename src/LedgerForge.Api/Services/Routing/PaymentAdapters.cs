using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;

namespace LedgerForge.Api.Services.Routing;

public static class PaymentAdapters
{
    public static (bool Ok, CanonicalPaymentMessage? Message, string? Error) FromSepa(
        SepaPaymentInputRequest req,
        string correlationId)
    {
        if (string.IsNullOrWhiteSpace(req.MsgId) || string.IsNullOrWhiteSpace(req.EndToEndId))
        {
            return (false, null, "MsgId and EndToEndId are required.");
        }

        if (req.InstdAmt <= 0m || decimal.Round(req.InstdAmt, 4) != req.InstdAmt)
        {
            return (false, null, "InstdAmt must be strictly positive with at most 4 decimal places.");
        }

        var currency = (req.Currency ?? string.Empty).Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            return (false, null, "Currency must be a 3-letter ISO-4217 code.");
        }

        if (req.ReqdExctnDtUtc.Offset != TimeSpan.Zero)
        {
            return (false, null, "ReqdExctnDtUtc must be explicit UTC (+00:00 / Z).");
        }

        var debtorIban = (req.DebtorIban ?? string.Empty).Trim().ToUpperInvariant();
        var creditorIban = (req.CreditorIban ?? string.Empty).Trim().ToUpperInvariant();
        if (debtorIban.Length < 15 || creditorIban.Length < 15)
        {
            return (false, null, "DebtorIban and CreditorIban must be valid synthetic IBAN strings.");
        }

        var debtorCountry = debtorIban[..2];
        var creditorCountry = creditorIban[..2];
        var riskScore = debtorCountry is "XX" or "ZZ" || creditorCountry is "XX" or "ZZ" ? 95 : 15;

        var msg = new CanonicalPaymentMessage(
            MessageId: req.MsgId.Trim(),
            Channel: PaymentChannel.SepaCreditTransfer,
            EndToEndReference: req.EndToEndId.Trim(),
            Amount: req.InstdAmt,
            Currency: currency,
            ValueDateUtc: req.ReqdExctnDtUtc,
            DebtorAccountCode: (req.DebtorLedgerAccountCode ?? string.Empty).Trim().ToUpperInvariant(),
            CreditorAccountCode: (req.CreditorLedgerAccountCode ?? string.Empty).Trim().ToUpperInvariant(),
            DebtorCountryIso2: debtorCountry,
            CreditorCountryIso2: creditorCountry,
            RiskSignalScore: riskScore,
            CorrelationId: correlationId);

        return (true, msg, null);
    }

    public static (bool Ok, CanonicalPaymentMessage? Message, string? Error) FromCard(
        CardPaymentInputRequest req,
        string correlationId)
    {
        if (string.IsNullOrWhiteSpace(req.RetrievalReferenceNumber) || string.IsNullOrWhiteSpace(req.Stan))
        {
            return (false, null, "RetrievalReferenceNumber and Stan are required.");
        }

        var token = (req.MaskedPanToken ?? string.Empty).Trim();
        var digitsOnly = token.Replace(" ", "").Replace("-", "");
        if (digitsOnly.Length >= 13 && digitsOnly.All(char.IsAsciiDigit))
        {
            return (false, null, "Unmasked full PAN detected. Only masked or tokenized PAN values are permitted.");
        }

        if (req.DecimalAmount <= 0m || decimal.Round(req.DecimalAmount, 4) != req.DecimalAmount)
        {
            return (false, null, "DecimalAmount must be strictly positive with at most 4 decimal places.");
        }

        var currency = (req.Currency ?? string.Empty).Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            return (false, null, "Currency must be a 3-letter ISO-4217 code.");
        }

        if (req.CaptureTimestampUtc.Offset != TimeSpan.Zero)
        {
            return (false, null, "CaptureTimestampUtc must be explicit UTC (+00:00 / Z).");
        }

        var merchantCountry = (req.MerchantCountryIso2 ?? string.Empty).Trim().ToUpperInvariant();
        var issuerCountry = (req.IssuerCountryIso2 ?? string.Empty).Trim().ToUpperInvariant();
        var crossBorder = !string.Equals(merchantCountry, issuerCountry, StringComparison.Ordinal);

        var riskScore = 10;
        if (!req.ThreeDsAuthenticated && crossBorder && req.DecimalAmount >= 1000m)
        {
            riskScore += 50;
        }
        if (req.Mcc is "7995" or "6051" or "6211")
        {
            riskScore += 30;
        }
        if (merchantCountry is "XX" or "ZZ" || issuerCountry is "XX" or "ZZ")
        {
            riskScore = 95;
        }

        var msg = new CanonicalPaymentMessage(
            MessageId: $"{req.RetrievalReferenceNumber.Trim()}:{req.Stan.Trim()}",
            Channel: PaymentChannel.CardAuthorizationSettlement,
            EndToEndReference: req.RetrievalReferenceNumber.Trim(),
            Amount: req.DecimalAmount,
            Currency: currency,
            ValueDateUtc: req.CaptureTimestampUtc,
            DebtorAccountCode: (req.CardSchemeClearingAccountCode ?? string.Empty).Trim().ToUpperInvariant(),
            CreditorAccountCode: (req.MerchantSettlementAccountCode ?? string.Empty).Trim().ToUpperInvariant(),
            DebtorCountryIso2: issuerCountry,
            CreditorCountryIso2: merchantCountry,
            RiskSignalScore: Math.Clamp(riskScore, 0, 100),
            CorrelationId: correlationId);

        return (true, msg, null);
    }
}
