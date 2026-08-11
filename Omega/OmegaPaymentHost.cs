namespace Omega
{
    public sealed class OmegaPaymentHost
    {
        private readonly ProxyManager _proxyManager;
        private readonly CardManager _cardManager;
        private readonly EMVManager _emvManager;
        private readonly BatchManager _batchManager;
        private readonly PacketManager _packetManager;
        private readonly ReceiptManager _receiptManager;
        private readonly OmegaLogger _logger;

        public event Action<string, int>? TransactionStarted;

        public OmegaPaymentHost(OmegaOptions? options = null)
        {
            var effectiveOptions = options ?? new OmegaOptions();
            var store = new OmegaNvpStore();
            _logger = new OmegaLogger(store);
            _proxyManager = new ProxyManager(effectiveOptions, _logger);
            _cardManager = new CardManager(_logger);
            _emvManager = new EMVManager(_logger);
            _batchManager = new BatchManager(_logger);
            var hostManager = new HostManager(effectiveOptions, _logger);
            _packetManager = new PacketManager(effectiveOptions, hostManager, _batchManager, _logger);
            _receiptManager = new ReceiptManager(_logger);
        }

        public string LogPath => _logger.FilePath;

        public async Task<OmegaTransactionResult> ProcessSaleAsync(
            OmegaTransactionRequest request,
            CancellationToken cancellationToken = default)
        {
            ProxyTransactionContext context = _proxyManager.StartTransaction(request);
            TransactionStarted?.Invoke(context.TrsId, context.TrsNum);

            if (string.Equals(request.TransactionType, "CASH", StringComparison.OrdinalIgnoreCase))
            {
                _logger.AddNvp("OmegaPaymentHost", context, "cg.TENDERTYPE", "CASH");
                _logger.AddNvp("OmegaPaymentHost", context, "bg.HOSTROUTED", "false");
                _logger.AddNvp("OmegaPaymentHost", context, "am.CASHTENDERED", request.CashTendered.ToString("0.00"));
                _logger.AddNvp("OmegaPaymentHost", context, "am.CASHCHANGE", (request.CashTendered - request.Amount).ToString("0.00"));
                _batchManager.AssignToBatch(context);

                var cashResponse = BuildCashApproval(context);
                _receiptManager.AddReceipt(context, cashResponse);
                return _proxyManager.RelayResult(BuildResult(context, cashResponse), context);
            }

            if (!_cardManager.ValidateCard(context, out string cardReason))
            {
                var declined = BuildLocalDecline(context, "14", cardReason);
                _receiptManager.AddReceipt(context, declined);
                return _proxyManager.RelayResult(BuildResult(context, declined), context);
            }

            _emvManager.EnsureMandatoryTags(context);
            _batchManager.AssignToBatch(context);

            Dictionary<string, string> response = await _packetManager.SendAndParseAsync(context, cancellationToken);
            _receiptManager.AddReceipt(context, response);

            return _proxyManager.RelayResult(BuildResult(context, response), context);
        }

        private static Dictionary<string, string> BuildLocalDecline(
            ProxyTransactionContext context,
            string responseCode,
            string reason)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sg.TRSID"] = context.TrsId.ToString(),
                ["ng.TRSNUM"] = context.TrsNum.ToString(),
                ["cg.HOSTRESPCODE"] = responseCode,
                ["sg.HOSTAUTHCODE"] = "",
                ["sg.HOSTREFNUM"] = "",
                ["bg.APPROVEDFLAG"] = "false",
                ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o"),
                ["sg.RESPONSEREASON"] = reason
            };
        }

        private static Dictionary<string, string> BuildCashApproval(ProxyTransactionContext context)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sg.TRSID"] = context.TrsId,
                ["ng.TRSNUM"] = context.TrsNum.ToString(),
                ["cg.HOSTRESPCODE"] = "00",
                ["sg.HOSTAUTHCODE"] = "CASH",
                ["sg.HOSTREFNUM"] = "",
                ["bg.APPROVEDFLAG"] = "true",
                ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o"),
                ["sg.RESPONSEREASON"] = "Cash tender accepted"
            };
        }

        private static OmegaTransactionResult BuildResult(
            ProxyTransactionContext context,
            Dictionary<string, string> response)
        {
            bool approved = response.TryGetValue("bg.APPROVEDFLAG", out string? flag) &&
                            bool.TryParse(flag, out bool parsed) &&
                            parsed;

            return new OmegaTransactionResult
            {
                TrsId = context.TrsId,
                TrsNum = context.TrsNum,
                Amount = context.Request.Amount,
                CardMethod = context.Request.CardMethod,
                Approved = approved,
                HostResponseCode = response.GetValueOrDefault("cg.HOSTRESPCODE", ""),
                HostAuthCode = response.GetValueOrDefault("sg.HOSTAUTHCODE", ""),
                HostReferenceNumber = response.GetValueOrDefault("sg.HOSTREFNUM", ""),
                ResponseReason = response.GetValueOrDefault("sg.RESPONSEREASON", ""),
                ReceiptId = response.GetValueOrDefault("sg.RECEIPTID", ""),
                ReceiptText = response.GetValueOrDefault("so.RECEIPTTEXT", "")
            };
        }
    }
}
