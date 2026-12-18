using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>
    /// Keeps the terminal's open batch. Approved card sales (online or offline) and cash sales go in,
    /// declines come back out. At end of day the card side gets reconciled against the host with a 0500.
    /// </summary>
    public sealed class BatchManager
    {
        private readonly OmegaLogger _logger;
        private readonly OmegaStateStore _state;

        public BatchManager(OmegaLogger logger, OmegaStateStore state)
        {
            _logger = logger;
            _state = state;
        }

        public string CurrentBatchId => FormatBatchId(_state.Read(s => s.BatchNumber));

        public static string FormatBatchId(int number) => $"B{number:000}";

        /// <summary>Tags the transaction with the open batch before it goes to the host.</summary>
        public void TagWithBatch(ProxyTransactionContext context)
        {
            string batchId = CurrentBatchId;
            _logger.GGetNvp("BatchManager", context, "sg.BATCHID");
            _logger.GAddNvp("BatchManager", context, "sg.BATCHID", batchId);
            _logger.AddNvp("BatchManager", context, "sg.BATCHID", batchId);
        }

        /// <summary>Only call this once the sale is actually approved.</summary>
        public void AddApproved(ProxyTransactionContext context, bool offline)
        {
            int position = _state.Update(state =>
            {
                state.OpenBatch.RemoveAll(entry => entry.TrsId == context.TrsId);
                state.OpenBatch.Add(new BatchEntry
                {
                    TrsId = context.TrsId,
                    TrsNum = context.TrsNum,
                    Stan = context.Stan,
                    Amount = context.Request.Amount,
                    Tender = context.Request.IsCash ? "CASH" : context.Request.CardMethod.ToUpperInvariant(),
                    Offline = offline,
                    TimestampUtc = DateTime.UtcNow
                });
                return state.OpenBatch.Count;
            });

            _logger.AddNvp("BatchManager", context, "ng.BATCHSEQ", position.ToString(CultureInfo.InvariantCulture));
            _logger.AddNvp("BatchManager", context, "bg.INBATCH", "true");
        }

        public void MarkNotInBatch(ProxyTransactionContext context, string reason)
        {
            _state.Update(state => state.OpenBatch.RemoveAll(entry => entry.TrsId == context.TrsId));
            _logger.AddNvp("BatchManager", context, "bg.INBATCH", "false");
            _logger.Note("BatchManager", context, $"Not added to batch: {reason}");
        }

        public BatchTotals GetTotals() => _state.Read(state =>
        {
            var card = state.OpenBatch.Where(e => e.Tender != "CASH").ToList();
            var cash = state.OpenBatch.Where(e => e.Tender == "CASH").ToList();
            return new BatchTotals(
                FormatBatchId(state.BatchNumber),
                card.Count, card.Sum(e => e.Amount),
                cash.Count, cash.Sum(e => e.Amount),
                card.Count(e => e.Offline));
        });

        /// <summary>The 0500 reconciliation request. Card totals only, cash never touches the host.</summary>
        public Dictionary<string, string> BuildSettlementPacket(BatchTotals totals, OmegaOptions options) => new(StringComparer.OrdinalIgnoreCase)
        {
            ["sg.MTI"] = "0500",
            ["sg.TERMINALID"] = options.TerminalId,
            ["sg.MERCHANTID"] = options.MerchantId,
            ["sg.BATCHID"] = totals.BatchId,
            ["ng.CARDCOUNT"] = totals.CardCount.ToString(CultureInfo.InvariantCulture),
            ["am.CARDTOTAL"] = Money.ToWire(totals.CardTotal),
            ["dg.REQTIMESTAMP"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
        };

        /// <summary>Clears the batch and moves to the next batch number.</summary>
        public string OpenNextBatch() => _state.Update(state =>
        {
            state.OpenBatch.Clear();
            state.BatchNumber = state.BatchNumber >= 999 ? 1 : state.BatchNumber + 1;
            return FormatBatchId(state.BatchNumber);
        });
    }

    public sealed record BatchTotals(
        string BatchId,
        int CardCount,
        decimal CardTotal,
        int CashCount,
        decimal CashTotal,
        int OfflineCount);
}
