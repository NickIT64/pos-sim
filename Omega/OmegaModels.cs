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
    }

    public sealed class PaymentCardData
    {
        public string Pan { get; init; } = "4111111111111111";
        public string ExpDate { get; init; } = DateTime.UtcNow.AddYears(2).ToString("yyMM");
        public string CardholderName { get; init; } = "SIMULATED CARDHOLDER";
        public string CardBrand { get; init; } = "VISA";
        public string Track2 { get; init; } = "4111111111111111=30011200000000000000";
        public Dictionary<string, string> EmvTags { get; init; } = new(StringComparer.OrdinalIgnoreCase);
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

        public int NextLogStep() => ++_logStep;
    }

    public sealed class OmegaTransactionResult
    {
        public string TrsId { get; init; } = "";
        public int TrsNum { get; init; }
        public decimal Amount { get; init; }
        public string CardMethod { get; init; } = "";
        public bool Approved { get; init; }
        public string HostResponseCode { get; init; } = "";
        public string HostAuthCode { get; init; } = "";
        public string HostReferenceNumber { get; init; } = "";
        public string ResponseReason { get; init; } = "";
        public string ReceiptId { get; init; } = "";
        public string ReceiptText { get; init; } = "";
    }
}
