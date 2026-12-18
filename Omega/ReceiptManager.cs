using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>Builds the short receipt text the register shows after a sale.</summary>
    public sealed class ReceiptManager
    {
        private readonly OmegaLogger _logger;

        public ReceiptManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public void AddReceipt(ProxyTransactionContext context, Dictionary<string, string> response)
        {
            bool approved = IsApproved(response);
            bool offline = response.GetValueOrDefault("cg.HOSTRESPCODE", "") == ResponseCodes.OfflineApproved;

            string receiptId = $"R{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{context.TrsNum % 10000:0000}";
            string reason = response.GetValueOrDefault("sg.RESPONSEREASON", approved ? "Approved" : "Declined");
            string auth = response.GetValueOrDefault("sg.HOSTAUTHCODE", "");
            string code = response.GetValueOrDefault("cg.HOSTRESPCODE", "");
            var request = context.Request;

            string headline = offline ? "APPROVED OFFLINE" : approved ? "APPROVED" : "DECLINED";
            string detail = request.IsCash
                ? $"CASH {Money.ToWire(request.CashTendered)}  CHANGE {Money.ToWire(request.CashTendered - request.Amount)}"
                : $"TRS# {context.TrsNum}  AMT {Money.ToWire(request.Amount)}";
            string footer = request.IsCash
                ? $"CODE {code}  CASH"
                : offline
                    ? $"CODE {code}  STORED, SENT LATER"
                    : approved
                        ? $"CODE {code}  AUTH {auth}"
                        : $"CODE {code}  {ShortReason(reason)}";

            string receiptText = $"{headline}\n{detail}\n{footer}";

            response["sg.RECEIPTID"] = receiptId;
            response["bo.RECEIPTPRINTED"] = "false";
            response["so.RECEIPTTEXT"] = receiptText;

            _logger.AddNvp("ReceiptManager", context, "sg.RECEIPTID", receiptId);
            _logger.AddNvp("ReceiptManager", context, "so.RECEIPTTEXT", receiptText);
        }

        public static bool IsApproved(IReadOnlyDictionary<string, string> response) =>
            response.TryGetValue("bg.APPROVEDFLAG", out string? flag) &&
            bool.TryParse(flag, out bool parsed) &&
            parsed;

        private static string ShortReason(string reason)
        {
            if (reason.StartsWith("Host unavailable", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("No host response", StringComparison.OrdinalIgnoreCase))
            {
                return "HOST UNAVAILABLE";
            }

            return reason.Length <= 22 ? reason.ToUpperInvariant() : reason[..22].ToUpperInvariant();
        }
    }
}
