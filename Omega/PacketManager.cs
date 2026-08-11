using POS.Shared;

namespace Omega
{
    public sealed class PacketManager
    {
        private readonly OmegaOptions _options;
        private readonly HostManager _hostManager;
        private readonly BatchManager _batchManager;
        private readonly OmegaLogger _logger;

        public PacketManager(
            OmegaOptions options,
            HostManager hostManager,
            BatchManager batchManager,
            OmegaLogger logger)
        {
            _options = options;
            _hostManager = hostManager;
            _batchManager = batchManager;
            _logger = logger;
        }

        public async Task<Dictionary<string, string>> SendAndParseAsync(
            ProxyTransactionContext context,
            CancellationToken cancellationToken = default)
        {
            string packet = BuildPacket(context);
            string responsePacket = await _hostManager.SendAsync(context, packet, cancellationToken);
            var response = NvpPacket.Parse(responsePacket);

            bool approved = response.TryGetValue("bg.APPROVEDFLAG", out string? approvedFlag) &&
                            bool.TryParse(approvedFlag, out bool parsed) &&
                            parsed;

            string reason = response.GetValueOrDefault("sg.RESPONSEREASON", approved ? "Approved" : "Declined");
            if (!approved)
            {
                _batchManager.RemoveFromBatch(context, reason);
            }

            foreach (var pair in response)
            {
                _logger.AddNvp("PacketManager", context, pair.Key, pair.Value);
            }

            return response;
        }

        private string BuildPacket(ProxyTransactionContext context)
        {
            _logger.AddNvp("PacketManager", context, "sg.PACKETVERSION", "1.0");
            _logger.AddNvp("PacketManager", context, "sg.MTI", "0200");
            _logger.AddNvp("PacketManager", context, "sg.PROCESSINGCODE", context.Request.ProcessingCode);
            _logger.AddNvp("PacketManager", context, "sg.BITMAP", "SIMULATED");
            _logger.AddNvp("PacketManager", context, "sg.HOSTIP", _options.HostIp);
            _logger.AddNvp("PacketManager", context, "ng.HOSTPORT", _options.HostPort.ToString());
            _logger.AddNvp("PacketManager", context, "ng.CONNTIMEOUTMS", _options.ConnectionTimeoutMs.ToString());
            _logger.AddNvp("PacketManager", context, "bg.CONNECTIONSTATUS", "false");
            _logger.AddNvp("PacketManager", context, "ao.TIPAMOUNT", "0.00");
            _logger.AddNvp("PacketManager", context, "ao.CASHBACKAMOUNT", "0.00");
            _logger.AddNvp("PacketManager", context, "bg.CLONEFLAG", "false");

            string packetWithoutLength = NvpPacket.Serialize(context.Nvp);
            _logger.AddNvp("PacketManager", context, "ng.PACKETLENGTH", packetWithoutLength.Length.ToString());

            return NvpPacket.Serialize(context.Nvp);
        }
    }
}
