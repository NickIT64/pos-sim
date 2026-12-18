using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>
    /// Front door of Omega. Hands out TRS numbers and STANs, writes the opening NVPs for a sale
    /// and relays the final result back to the register.
    /// </summary>
    public sealed class ProxyManager
    {
        private const int MaxStan = 999_999;

        private readonly OmegaOptions _options;
        private readonly OmegaLogger _logger;
        private readonly OmegaStateStore _state;

        public ProxyManager(OmegaOptions options, OmegaLogger logger, OmegaStateStore state)
        {
            _options = options;
            _logger = logger;
            _state = state;
        }

        public ProxyTransactionContext StartTransaction(OmegaTransactionRequest request)
        {
            var now = DateTime.Now;
            string today = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            // TRS numbers restart every day. The STAN is a rolling 6 digit counter (ISO 8583 field 11)
            // that wraps at 999999. Both survive restarts so the host never sees a repeat.
            var (trsNum, stan) = _state.Update(state =>
            {
                if (state.SequenceDate != today)
                {
                    state.SequenceDate = today;
                    state.LastTrsNum = OmegaLogger.DefaultTrsNumBase;
                }

                state.LastTrsNum++;
                state.LastStan = state.LastStan >= MaxStan ? 1 : state.LastStan + 1;
                return (state.LastTrsNum, state.LastStan);
            });

            var context = new ProxyTransactionContext
            {
                TrsId = GenerateTrsId(trsNum, _options.TerminalId),
                TrsNum = trsNum,
                Stan = stan,
                Request = request
            };

            _logger.LogStartTransaction("ProxyManager", context);
            _logger.AddNvp("ProxyManager", context, "sg.TRSID", context.TrsId);
            _logger.AddNvp("ProxyManager", context, "ng.TRSNUM", Invariant(trsNum));
            _logger.AddNvp("ProxyManager", context, "cg.TRSTYPE", request.TransactionType);
            _logger.AddNvp("ProxyManager", context, "am.AMOUNT", Money.ToWire(request.Amount));
            _logger.AddNvp("ProxyManager", context, "co.CURRENCY", _options.Currency);
            _logger.AddNvp("ProxyManager", context, "dg.TRSDATE", today);
            _logger.AddNvp("ProxyManager", context, "tg.TRSTIME", now.ToString("HHmmss", CultureInfo.InvariantCulture));
            _logger.AddNvp("ProxyManager", context, "sg.MERCHANTID", _options.MerchantId);
            _logger.AddNvp("ProxyManager", context, "sg.TERMINALID", _options.TerminalId);
            _logger.AddNvp("ProxyManager", context, "ng.STAN", stan.ToString("000000", CultureInfo.InvariantCulture));
            _logger.AddNvp("ProxyManager", context, "ng.ITEMCOUNT", Invariant(request.LineItems.Count));

            for (int index = 0; index < request.LineItems.Count; index++)
            {
                var item = request.LineItems[index];
                int position = index + 1;
                _logger.AddNvp("ProxyManager", context, $"sg.ITEM{position}PLU", item.Plu);
                _logger.AddNvp("ProxyManager", context, $"sg.ITEM{position}NAME", item.Name);
                _logger.AddNvp("ProxyManager", context, $"am.ITEM{position}PRICE", Money.ToWire(item.UnitPrice));
                _logger.AddNvp("ProxyManager", context, $"ng.ITEM{position}QTY", Invariant(item.Quantity));
            }

            return context;
        }

        public OmegaTransactionResult RelayResult(OmegaTransactionResult result, ProxyTransactionContext context)
        {
            _logger.AddNvp("ProxyManager", context, "bg.APPROVEDFLAG", result.Approved.ToString().ToLowerInvariant());
            _logger.AddNvp("ProxyManager", context, "cg.HOSTRESPCODE", result.HostResponseCode);
            _logger.AddNvp("ProxyManager", context, "sg.RESPONSEREASON", result.ResponseReason);
            return result;
        }

        /// <summary>Same look as before (base36 TRS number + "G-"), but the suffix comes from the terminal ID now so lanes can't collide.</summary>
        public static string GenerateTrsId(int trsNum, string terminalId)
        {
            string lane = new string(terminalId.Where(char.IsAsciiDigit).ToArray()).PadLeft(3, '0');
            return $"{ToBase36(trsNum)}G-SLTP{lane[^3..]}{Random.Shared.Next(10, 100)}";
        }

        public static string ToBase36(int value)
        {
            const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            if (value <= 0) return "0";

            var chars = new Stack<char>();
            while (value > 0)
            {
                chars.Push(digits[value % 36]);
                value /= 36;
            }

            return new string(chars.ToArray());
        }

        private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
