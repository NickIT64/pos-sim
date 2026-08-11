namespace Omega
{
    public sealed class ProxyManager
    {
        private readonly OmegaOptions _options;
        private readonly OmegaLogger _logger;
        private readonly object _lock = new();
        private DateOnly _sequenceDate = DateOnly.FromDateTime(DateTime.Now);
        private int _lastTrsNum = OmegaLogger.DefaultTrsNumBase;
        private int _lastStan;

        public ProxyManager(OmegaOptions options, OmegaLogger logger)
        {
            _options = options;
            _logger = logger;
        }

        public ProxyTransactionContext StartTransaction(OmegaTransactionRequest request)
        {
            int trsNum;
            int stan;

            lock (_lock)
            {
                var today = DateOnly.FromDateTime(DateTime.Now);
                if (today != _sequenceDate)
                {
                    _sequenceDate = today;
                    _lastTrsNum = OmegaLogger.DefaultTrsNumBase;
                    _lastStan = 0;
                }

                trsNum = ++_lastTrsNum;
                stan = ++_lastStan;
            }

            var now = DateTime.Now;
            string trsId = GenerateTrsId(trsNum);
            var context = new ProxyTransactionContext
            {
                TrsId = trsId,
                TrsNum = trsNum,
                Stan = stan,
                Request = request
            };

            _logger.LogStartTransaction("ProxyManager", context);
            _logger.AddNvp("ProxyManager", context, "sg.TRSID", context.TrsId);
            _logger.AddNvp("ProxyManager", context, "ng.TRSNUM", trsNum.ToString());
            _logger.AddNvp("ProxyManager", context, "cg.TRSTYPE", request.TransactionType);
            _logger.AddNvp("ProxyManager", context, "am.AMOUNT", request.Amount.ToString("0.00"));
            _logger.AddNvp("ProxyManager", context, "co.CURRENCY", _options.Currency);
            _logger.AddNvp("ProxyManager", context, "dg.TRSDATE", now.ToString("yyyyMMdd"));
            _logger.AddNvp("ProxyManager", context, "tg.TRSTIME", now.ToString("HHmmss"));
            _logger.AddNvp("ProxyManager", context, "sg.MERCHANTID", _options.MerchantId);
            _logger.AddNvp("ProxyManager", context, "sg.TERMINALID", _options.TerminalId);
            _logger.AddNvp("ProxyManager", context, "ng.STAN", stan.ToString());
            _logger.AddNvp("ProxyManager", context, "ng.ITEMCOUNT", request.LineItems.Count.ToString());

            for (int index = 0; index < request.LineItems.Count; index++)
            {
                var item = request.LineItems[index];
                int position = index + 1;
                _logger.AddNvp("ProxyManager", context, $"sg.ITEM{position}PLU", item.Plu);
                _logger.AddNvp("ProxyManager", context, $"sg.ITEM{position}NAME", item.Name);
                _logger.AddNvp("ProxyManager", context, $"am.ITEM{position}PRICE", item.UnitPrice.ToString("0.00"));
                _logger.AddNvp("ProxyManager", context, $"ng.ITEM{position}QTY", item.Quantity.ToString());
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

        private static string GenerateTrsId(int trsNum)
        {
            return $"{ToBase36(trsNum)}G-SLTP{Random.Shared.Next(1000, 10000)}";
        }

        private static string ToBase36(int value)
        {
            const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            if (value <= 0)
            {
                return "0";
            }

            var chars = new Stack<char>();
            while (value > 0)
            {
                chars.Push(digits[value % 36]);
                value /= 36;
            }

            return new string(chars.ToArray());
        }
    }
}
