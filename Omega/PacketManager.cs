using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>Builds the 0200 request out of the transaction NVPs and turns the reply back into NVPs.</summary>
    public sealed class PacketManager
    {
        private readonly OmegaOptions _options;
        private readonly HostManager _hostManager;
        private readonly OmegaLogger _logger;

        public PacketManager(OmegaOptions options, HostManager hostManager, OmegaLogger logger)
        {
            _options = options;
            _hostManager = hostManager;
            _logger = logger;
        }

        public Dictionary<string, string> BuildAuthorizationPacket(ProxyTransactionContext context)
        {
            _logger.AddNvp("PacketManager", context, "sg.PACKETVERSION", "1.1");
            _logger.AddNvp("PacketManager", context, "sg.MTI", "0200");
            _logger.AddNvp("PacketManager", context, "sg.PROCESSINGCODE", context.Request.ProcessingCode);
            _logger.AddNvp("PacketManager", context, "sg.BITMAP", "SIMULATED");
            _logger.AddNvp("PacketManager", context, "ao.TIPAMOUNT", "0.00");
            _logger.AddNvp("PacketManager", context, "ao.CASHBACKAMOUNT", "0.00");
            _logger.AddNvp("PacketManager", context, "bg.CLONEFLAG", "false");

            // Only send what the host needs. Line items, log bookkeeping and connection settings stay local.
            var packet = context.Nvp
                .Where(pair => !IsLocalOnly(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

            int length = NvpPacket.Serialize(packet).Length;
            packet["ng.PACKETLENGTH"] = length.ToString(CultureInfo.InvariantCulture);
            _logger.AddNvp("PacketManager", context, "ng.PACKETLENGTH", packet["ng.PACKETLENGTH"]);
            return packet;
        }

        public async Task<(HostReply Reply, Dictionary<string, string> Response)> SendAsync(
            ProxyTransactionContext context,
            Dictionary<string, string> packet,
            CancellationToken cancellationToken = default)
        {
            HostReply reply = await _hostManager.SendAsync(context, NvpPacket.Serialize(packet), cancellationToken);
            if (reply.Delivery != HostDelivery.Answered)
            {
                return (reply, HostManager.BuildUnavailableResponse(reply.Reason));
            }

            var response = NvpPacket.Parse(reply.Packet);
            foreach (var pair in response)
            {
                _logger.AddNvp("PacketManager", context, pair.Key, pair.Value);
            }

            return (reply, response);
        }

        private static bool IsLocalOnly(string key) =>
            key.StartsWith("sg.ITEM", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("am.ITEM", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("ng.ITEM", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("sm.STARTTRAN", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("sg.RESPONSEREASON", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("bg.CARDVALID", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("bg.CONNECTIONSTATUS", StringComparison.OrdinalIgnoreCase);
    }
}
