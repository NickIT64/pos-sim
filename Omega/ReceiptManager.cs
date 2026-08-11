namespace Omega
{
    public sealed class ReceiptManager
    {
        private readonly OmegaLogger _logger;

        public ReceiptManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public void AddReceipt(ProxyTransactionContext context, Dictionary<string, string> response)
        {
            bool approved = response.TryGetValue("bg.APPROVEDFLAG", out string? flag) &&
                            bool.TryParse(flag, out bool parsed) &&
                            parsed;

            string receiptId = $"R{DateTime.UtcNow:yyyyMMddHHmmss}{context.TrsNum:0000}";
            string reason = response.GetValueOrDefault("sg.RESPONSEREASON", approved ? "Approved" : "Declined");
            string auth = response.GetValueOrDefault("sg.HOSTAUTHCODE", "");
            string code = response.GetValueOrDefault("cg.HOSTRESPCODE", "");
            string displayReason = approved
                ? string.Equals(context.Request.TransactionType, "CASH", StringComparison.OrdinalIgnoreCase)
                    ? "CASH"
                    : $"AUTH {auth}"
                : ShortReason(reason);

            string receiptText = string.Equals(context.Request.TransactionType, "CASH", StringComparison.OrdinalIgnoreCase)
                ? $"{(approved ? "APPROVED" : "DECLINED")}\nCASH {context.Request.CashTendered:0.00}  CHANGE {context.Request.CashTendered - context.Request.Amount:0.00}\nCODE {code}  {displayReason}"
                : $"{(approved ? "APPROVED" : "DECLINED")}\nTRS# {context.TrsNum}  AMT {context.Request.Amount:0.00}\nCODE {code}  {displayReason}";

            response["sg.RECEIPTID"] = receiptId;
            response["bo.RECEIPTPRINTED"] = "false";
            response["so.RECEIPTTEXT"] = receiptText;

            _logger.AddNvp("ReceiptManager", context, "sg.RECEIPTID", receiptId);
            _logger.AddNvp("ReceiptManager", context, "bg.APPROVEDFLAG", approved.ToString().ToLowerInvariant());
            _logger.AddNvp("ReceiptManager", context, "so.RECEIPTTEXT", receiptText);
        }

        private static string ShortReason(string reason)
        {
            if (reason.StartsWith("Host unavailable", StringComparison.OrdinalIgnoreCase))
            {
                return "HOST UNAVAILABLE";
            }

            return reason.Length <= 22 ? reason.ToUpperInvariant() : reason[..22].ToUpperInvariant();
        }
    }
}
