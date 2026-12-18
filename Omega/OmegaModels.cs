using POS.Shared;

namespace Omega
{
    public sealed class OmegaOptions
    {
        public string HostIp { get; init; } = "127.0.0.1";
        public int HostPort { get; init; } = 9100;
        public int ConnectionTimeoutMs { get; init; } = 5000;
        public string MerchantId { get; init; } = "OMEGA-MERCHANT-001";
        public string TerminalId { get; init; } = "TERM-001";
        public string Currency { get; init; } = "USD";

        /// <summary>
        /// Store-and-forward floor limit. If the host is unreachable and the sale is at or under this,
        /// the terminal approves it offline and queues it. Over it, it declines with 91. Set to 0 to turn SAF off.
        /// </summary>
        public decimal SafFloorLimit { get; init; } = 50.00m;

        /// <summary>Where sequence numbers, the open batch and the SAF queue are kept between restarts.</summary>
        public string? StateDirectory { get; init; }

        /// <summary>Where the Omega trace log goes. Defaults to %AppData%\POS-SIM\Logs.</summary>
        public string? LogDirectory { get; init; }
    }

    /// <summary>
    /// Card data for a simulated read. Defaults to the standard Visa test PAN.
    /// Never put real card numbers in here.
    /// </summary>
    public sealed class PaymentCardData
    {
        public string Pan { get; init; } = "4111111111111111";
        public string ExpDate { get; init; } = DateTime.UtcNow.AddYears(2).ToString("yyMM", System.Globalization.CultureInfo.InvariantCulture);
        public string CardholderName { get; init; } = "SIMULATED CARDHOLDER";
        public string CardBrand { get; init; } = "VISA";
        public string? Track2 { get; init; }
        public Dictionary<string, string> EmvTags { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Track 2 equivalent data built from the PAN and expiry if nobody set one.</summary>
        public string EffectiveTrack2 => Track2 ?? $"{Pan}={ExpDate}1010000000000000";
    }

    public sealed class OmegaTransactionRequest
    {
        public decimal Amount { get; init; }
        public decimal CashTendered { get; init; }
        public string CardMethod { get; init; } = "TAP";
        public IReadOnlyList<OmegaLineItem> LineItems { get; init; } = Array.Empty<OmegaLineItem>();
        public PaymentCardData Card { get; init; } = new();
        public string TransactionType { get; init; } = "SALE";
        public string ProcessingCode { get; init; } = "000000";

        public bool IsCash => string.Equals(TransactionType, "CASH", StringComparison.OrdinalIgnoreCase);

        /// <summary>ISO 8583 field 22 style POS entry mode.</summary>
        public string PosEntryMode => CardMethod.ToUpperInvariant() switch
        {
            "TAP" => "071",
            "INSERT" => "051",
            "SWIPE" => "021",
            _ => "012"
        };
    }

    public sealed class OmegaLineItem
    {
        public string Plu { get; init; } = "";
        public string Name { get; init; } = "";
        public decimal UnitPrice { get; init; }
        public int Quantity { get; init; }
    }

    public sealed class ProxyTransactionContext
    {
        public string TrsId { get; init; } = "";
        public int TrsNum { get; init; }
        public int Stan { get; init; }
        public OmegaTransactionRequest Request { get; init; } = new();
        public Dictionary<string, string> Nvp { get; } = new(StringComparer.OrdinalIgnoreCase);

        private int _logStep;

        public int NextLogStep() => Interlocked.Increment(ref _logStep);
    }

    public sealed class OmegaTransactionResult
    {
        public string TrsId { get; init; } = "";
        public int TrsNum { get; init; }
        public int Stan { get; init; }
        public string TerminalId { get; init; } = "";
        public string BatchId { get; init; } = "";
        public decimal Amount { get; init; }
        public string CardMethod { get; init; } = "";
        public bool Approved { get; init; }

        /// <summary>True when the terminal approved it on its own because the host was down (SAF).</summary>
        public bool ApprovedOffline { get; init; }

        public string HostResponseCode { get; init; } = "";
        public string HostAuthCode { get; init; } = "";
        public string HostReferenceNumber { get; init; } = "";
        public string ResponseReason { get; init; } = "";
        public string ReceiptId { get; init; } = "";
        public string ReceiptText { get; init; } = "";
    }

    public sealed class BatchCloseResult
    {
        public bool Closed { get; init; }
        public bool InBalance { get; init; }
        public string BatchId { get; init; } = "";
        public string NextBatchId { get; init; } = "";
        public int CardCount { get; init; }
        public decimal CardTotal { get; init; }
        public int CashCount { get; init; }
        public decimal CashTotal { get; init; }
        public int HostCount { get; init; }
        public decimal HostTotal { get; init; }
        public string ResponseCode { get; init; } = "";
        public string Message { get; init; } = "";

        public string ToReport() =>
            $"BATCH {BatchId} {(Closed ? "CLOSED" : "NOT CLOSED")}\n" +
            $"CARD  {CardCount,3}  {Money.Display(CardTotal)}\n" +
            $"CASH  {CashCount,3}  {Money.Display(CashTotal)}\n" +
            (Closed ? $"HOST  {HostCount,3}  {Money.Display(HostTotal)}  RC {ResponseCode}\n" : "") +
            Message;
    }

    /// <summary>Response codes this simulator uses. Mostly standard ISO 8583 field 39 values.</summary>
    public static class ResponseCodes
    {
        public const string Approved = "00";
        public const string DoNotHonor = "05";
        public const string InvalidAmount = "13";
        public const string InvalidCard = "14";
        public const string ExpiredCard = "54";
        public const string ExceedsLimit = "61";
        public const string IssuerUnavailable = "91";
        public const string Duplicate = "94";
        public const string ReconcileError = "95";
        public const string OfflineApproved = "Y3";
    }
}
