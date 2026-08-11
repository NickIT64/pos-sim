namespace Omega
{
    public sealed class BatchManager
    {
        private readonly OmegaLogger _logger;
        private readonly object _lock = new();
        private readonly Dictionary<string, string> _batchAssignments = new(StringComparer.OrdinalIgnoreCase);
        private int _batchSequence;

        public BatchManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public void AssignToBatch(ProxyTransactionContext context)
        {
            int batchSequence;
            lock (_lock)
            {
                batchSequence = ++_batchSequence;
                _batchAssignments[context.TrsId] = "B001";
            }

            context.Nvp["sg.BATCHID"] = "B001";
            context.Nvp["ng.BATCHSEQ"] = batchSequence.ToString();
            context.Nvp["bg.INBATCH"] = "true";

            _logger.GGetNvp("BatchManager", context, "sg.BATCHID");
            _logger.GAddNvp("BatchManager", context, "sg.BATCHID", "B001");
            _logger.GAddNvp("BatchManager", context, "ng.BATCHSEQ", batchSequence.ToString());
            _logger.GAddNvp("BatchManager", context, "bg.INBATCH", "true");
        }

        public void RemoveFromBatch(ProxyTransactionContext context, string reason)
        {
            lock (_lock)
            {
                _batchAssignments.Remove(context.TrsId);
            }

            context.Nvp["bg.INBATCH"] = "false";
            _logger.GAddNvp("BatchManager", context, "bg.INBATCH", "false");
            _logger.AddNvp("BatchManager", context, "sg.TRSID", context.TrsId);
            _logger.AddNvp("BatchManager", context, "sg.RESPONSEREASON", reason);
        }
    }
}
