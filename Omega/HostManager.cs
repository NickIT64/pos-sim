using System.Net.Sockets;
using POS.Shared;

namespace Omega
{
    public sealed class HostManager
    {
        private readonly OmegaOptions _options;
        private readonly OmegaLogger _logger;

        public HostManager(OmegaOptions options, OmegaLogger logger)
        {
            _options = options;
            _logger = logger;
        }

        public async Task<string> SendAsync(
            ProxyTransactionContext context,
            string packet,
            CancellationToken cancellationToken = default)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.ConnectionTimeoutMs);

            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(_options.HostIp, _options.HostPort, timeoutCts.Token);

                await using NetworkStream stream = client.GetStream();
                using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(stream, leaveOpen: true);

                await writer.WriteLineAsync(packet.AsMemory(), timeoutCts.Token);
                string? response = await reader.ReadLineAsync(timeoutCts.Token);

                _logger.AddNvp("HostManager", context, "sg.HOSTIP", _options.HostIp);
                _logger.AddNvp("HostManager", context, "ng.HOSTPORT", _options.HostPort.ToString());
                _logger.AddNvp("HostManager", context, "bg.CONNECTIONSTATUS", "true");

                return response ?? "";
            }
            catch (Exception ex) when (ex is SocketException or TimeoutException or OperationCanceledException or IOException)
            {
                string reason = ex is SocketException socketException
                    ? $"Host unavailable: ZP200 is not listening on {_options.HostIp}:{_options.HostPort} ({socketException.SocketErrorCode})"
                    : $"Host unavailable: {ex.Message}";

                var response = new Dictionary<string, string>
                {
                    ["cg.HOSTRESPCODE"] = "91",
                    ["bg.APPROVEDFLAG"] = "false",
                    ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o"),
                    ["sg.RESPONSEREASON"] = reason,
                    ["bg.CONNECTIONSTATUS"] = "false"
                };

                foreach (var pair in response)
                {
                    _logger.AddNvp("HostManager", context, pair.Key, pair.Value, level: "WARN");
                }

                return NvpPacket.Serialize(response);
            }
        }
    }
}
