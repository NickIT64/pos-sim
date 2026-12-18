using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>
    /// The payment engine the register talks to. One instance per lane.
    /// Flow for a card sale: proxy -> card checks -> EMV tags -> batch tag -> send any stored
    /// offline sales -> 0200 to the host -> receipt -> batch.
    /// </summary>
    public sealed class OmegaPaymentHost
    {
        private readonly OmegaOptions _options;
        private readonly OmegaLogger _logger;
        private readonly OmegaStateStore _state;
        private readonly ProxyManager _proxyManager;
        private readonly CardManager _cardManager;
        private readonly EMVManager _emvManager;
        private readonly BatchManager _batchManager;
        private readonly HostManager _hostManager;
        private readonly PacketManager _packetManager;
        private readonly SafManager _safManager;
        private readonly ReceiptManager _receiptManager;

        public event Action<string, int>? TransactionStarted;

        public OmegaPaymentHost(OmegaOptions? options = null)
        {
            _options = options ?? new OmegaOptions();
            _logger = new OmegaLogger(new OmegaNvpStore(), _options.LogDirectory, _options.TerminalId);
            _state = new OmegaStateStore(_options.TerminalId, _options.StateDirectory ?? OmegaStateStore.DefaultDirectory);
            _proxyManager = new ProxyManager(_options, _logger, _state);
            _cardManager = new CardManager(_logger);
            _emvManager = new EMVManager(_logger);
            _batchManager = new BatchManager(_logger, _state);
            _hostManager = new HostManager(_options, _logger);
            _packetManager = new PacketManager(_options, _hostManager, _logger);
            _safManager = new SafManager(_logger, _state, _hostManager);
            _receiptManager = new ReceiptManager(_logger);
        }

        public string LogPath => _logger.FilePath;

        public string TerminalId => _options.TerminalId;

        public int PendingSafCount => _safManager.PendingCount;

        public decimal PendingSafTotal => _safManager.PendingTotal;

        public BatchTotals CurrentBatch => _batchManager.GetTotals();

        /// <summary>How many transactions still have NVPs held in memory. Should be zero between sales.</summary>
        public int OpenTransactionCount => _logger.Store.OpenTransactionCount;

        public async Task<OmegaTransactionResult> ProcessSaleAsync(
            OmegaTransactionRequest request,
            CancellationToken cancellationToken = default)
        {
            ProxyTransactionContext context = _proxyManager.StartTransaction(request);
            TransactionStarted?.Invoke(context.TrsId, context.TrsNum);

            try
            {
                return request.IsCash
                    ? ProcessCash(context)
                    : await ProcessCardAsync(context, cancellationToken);
            }
            finally
            {
                // The old version kept every transaction's NVPs in memory forever.
                _logger.Store.ForgetTransaction(context.TrsId);
            }
        }

        /// <summary>Sends any stored offline sales to the host. Returns how many went through.</summary>
        public Task<int> ForwardSafAsync(CancellationToken cancellationToken = default) =>
            _safManager.ForwardAsync(cancellationToken);

        /// <summary>
        /// End of day. Sends stored offline sales first, then the 0500 with the card totals.
        /// The batch only closes if the host agrees with our numbers.
        /// </summary>
        public async Task<BatchCloseResult> CloseBatchAsync(CancellationToken cancellationToken = default)
        {
            var context = new ProxyTransactionContext { TrsId = $"BATCH-{_options.TerminalId}" };

            await _safManager.ForwardAsync(cancellationToken);
            BatchTotals totals = _batchManager.GetTotals();

            if (_safManager.PendingCount > 0)
            {
                return NotClosed(totals, "",
                    $"{_safManager.PendingCount} offline sale(s) still waiting for the host. Close refused so the totals can't drift.");
            }

            var packet = _batchManager.BuildSettlementPacket(totals, _options);
            _logger.Note("BatchManager", context,
                $"0500 for {totals.BatchId}: {totals.CardCount} card sale(s), {Money.ToWire(totals.CardTotal)}");

            HostReply reply = await _hostManager.SendAsync(context, NvpPacket.Serialize(packet), cancellationToken);
            if (reply.Delivery != HostDelivery.Answered)
            {
                return NotClosed(totals, ResponseCodes.IssuerUnavailable, reply.Reason);
            }

            var response = NvpPacket.Parse(reply.Packet);
            string code = response.GetValueOrDefault("cg.HOSTRESPCODE", "");
            int hostCount = int.TryParse(response.GetValueOrDefault("ng.HOSTCARDCOUNT", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) ? c : 0;
            decimal hostTotal = Money.ParseWireOrZero(response.GetValueOrDefault("am.HOSTCARDTOTAL", ""));

            if (code != ResponseCodes.Approved)
            {
                return new BatchCloseResult
                {
                    Closed = false,
                    InBalance = false,
                    BatchId = totals.BatchId,
                    NextBatchId = totals.BatchId,
                    CardCount = totals.CardCount,
                    CardTotal = totals.CardTotal,
                    CashCount = totals.CashCount,
                    CashTotal = totals.CashTotal,
                    HostCount = hostCount,
                    HostTotal = hostTotal,
                    ResponseCode = code,
                    Message = code == ResponseCodes.ReconcileError
                        ? "Out of balance with the host. Batch left open, check the logs."
                        : response.GetValueOrDefault("sg.RESPONSEREASON", "Host refused the batch close")
                };
            }

            string next = _batchManager.OpenNextBatch();
            _logger.Note("BatchManager", context, $"Batch {totals.BatchId} closed in balance, now on {next}");

            return new BatchCloseResult
            {
                Closed = true,
                InBalance = true,
                BatchId = totals.BatchId,
                NextBatchId = next,
                CardCount = totals.CardCount,
                CardTotal = totals.CardTotal,
                CashCount = totals.CashCount,
                CashTotal = totals.CashTotal,
                HostCount = hostCount,
                HostTotal = hostTotal,
                ResponseCode = code,
                Message = $"In balance. Next batch {next}."
            };
        }

        private OmegaTransactionResult ProcessCash(ProxyTransactionContext context)
        {
            var request = context.Request;
            _logger.AddNvp("OmegaPaymentHost", context, "cg.TENDERTYPE", "CASH");
            _logger.AddNvp("OmegaPaymentHost", context, "bg.HOSTROUTED", "false");
            _logger.AddNvp("OmegaPaymentHost", context, "am.CASHTENDERED", Money.ToWire(request.CashTendered));
            _logger.AddNvp("OmegaPaymentHost", context, "am.CASHCHANGE", Money.ToWire(request.CashTendered - request.Amount));
            _batchManager.TagWithBatch(context);

            if (request.Amount <= 0 || request.CashTendered < request.Amount)
            {
                var declined = BuildLocalResponse(context, ResponseCodes.InvalidAmount, false, "",
                    request.Amount <= 0 ? "Invalid amount" : "Not enough cash tendered");
                return Finish(context, declined, offline: false);
            }

            var cash = BuildLocalResponse(context, ResponseCodes.Approved, true, "CASH", "Cash tender accepted");
            return Finish(context, cash, offline: false);
        }

        private async Task<OmegaTransactionResult> ProcessCardAsync(ProxyTransactionContext context, CancellationToken cancellationToken)
        {
            if (!_cardManager.ValidateCard(context, out string cardCode, out string cardReason))
            {
                return Finish(context, BuildLocalResponse(context, cardCode, false, "", cardReason), offline: false);
            }

            _emvManager.EnsureMandatoryTags(context);
            _batchManager.TagWithBatch(context);

            // Older offline sales go first so the host sees them in order.
            await _safManager.ForwardAsync(cancellationToken);

            var packet = _packetManager.BuildAuthorizationPacket(context);
            var (reply, response) = await _packetManager.SendAsync(context, packet, cancellationToken);

            if (reply.Delivery == HostDelivery.NotSent && CanApproveOffline(context))
            {
                _safManager.Enqueue(context, packet);
                var offline = BuildLocalResponse(context, ResponseCodes.OfflineApproved, true,
                    $"OFF{context.Stan % 1000:000}",
                    $"Approved offline (host down, under {Money.ToWire(_options.SafFloorLimit)} floor limit)");
                return Finish(context, offline, offline: true);
            }

            return Finish(context, response, offline: false);
        }

        private bool CanApproveOffline(ProxyTransactionContext context) =>
            _options.SafFloorLimit > 0 && context.Request.Amount <= _options.SafFloorLimit;

        private OmegaTransactionResult Finish(ProxyTransactionContext context, Dictionary<string, string> response, bool offline)
        {
            bool approved = ReceiptManager.IsApproved(response);
            if (approved)
            {
                _batchManager.AddApproved(context, offline);
            }
            else
            {
                _batchManager.MarkNotInBatch(context, response.GetValueOrDefault("sg.RESPONSEREASON", "Declined"));
            }

            _receiptManager.AddReceipt(context, response);

            var result = new OmegaTransactionResult
            {
                TrsId = context.TrsId,
                TrsNum = context.TrsNum,
                Stan = context.Stan,
                TerminalId = _options.TerminalId,
                BatchId = _batchManager.CurrentBatchId,
                Amount = context.Request.Amount,
                CardMethod = context.Request.IsCash ? "CASH" : context.Request.CardMethod,
                Approved = approved,
                ApprovedOffline = offline && approved,
                HostResponseCode = response.GetValueOrDefault("cg.HOSTRESPCODE", ""),
                HostAuthCode = response.GetValueOrDefault("sg.HOSTAUTHCODE", ""),
                HostReferenceNumber = response.GetValueOrDefault("sg.HOSTREFNUM", ""),
                ResponseReason = response.GetValueOrDefault("sg.RESPONSEREASON", ""),
                ReceiptId = response.GetValueOrDefault("sg.RECEIPTID", ""),
                ReceiptText = response.GetValueOrDefault("so.RECEIPTTEXT", "")
            };

            return _proxyManager.RelayResult(result, context);
        }

        private static Dictionary<string, string> BuildLocalResponse(
            ProxyTransactionContext context, string code, bool approved, string authCode, string reason) =>
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["sg.TRSID"] = context.TrsId,
                ["ng.TRSNUM"] = context.TrsNum.ToString(CultureInfo.InvariantCulture),
                ["cg.HOSTRESPCODE"] = code,
                ["sg.HOSTAUTHCODE"] = authCode,
                ["sg.HOSTREFNUM"] = "",
                ["bg.APPROVEDFLAG"] = approved ? "true" : "false",
                ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["sg.RESPONSEREASON"] = reason
            };

        private static BatchCloseResult NotClosed(BatchTotals totals, string code, string message) => new()
        {
            Closed = false,
            InBalance = false,
            BatchId = totals.BatchId,
            NextBatchId = totals.BatchId,
            CardCount = totals.CardCount,
            CardTotal = totals.CardTotal,
            CashCount = totals.CashCount,
            CashTotal = totals.CashTotal,
            ResponseCode = code,
            Message = message
        };
    }
}
