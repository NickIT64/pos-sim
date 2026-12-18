using System.Net.Sockets;
using POS.Shared;

namespace Omega
{
    /// <summary>How far a host request got. Matters for what the terminal is allowed to do next.</summary>
    public enum HostDelivery
    {
        /// <summary>Got a response back.</summary>
        Answered,

        /// <summary>Couldn't even connect. The host never saw it, so it's safe to approve offline (SAF).</summary>
        NotSent,

        /// <summary>
        /// Sent, but no answer in time. The host might have approved it. A real terminal sends a
        /// 0400 reversal here. We decline and log it, because approving offline could double charge.
        /// </summary>
        NoResponse
    }

    public sealed record HostReply(HostDelivery Delivery, string Packet, string Reason);

    public sealed class HostManager
    {
        private readonly OmegaOptions _options;
        private readonly OmegaLogger _logger;

        public HostManager(OmegaOptions options, OmegaLogger logger)
        {
            _options = options;
            _logger = logger;
        }

        public async Task<HostReply> SendAsync(
            ProxyTransactionContext context,
            string packet,
            CancellationToken cancellationToken = default)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.ConnectionTimeoutMs);

            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(_options.HostIp, _options.HostPort, timeoutCts.Token);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                string reason = ex is SocketException socketException
                    ? $"Host unavailable: nothing listening on {_options.HostIp}:{_options.HostPort} ({socketException.SocketErrorCode})"
                    : $"Host unavailable: connect timed out after {_options.ConnectionTimeoutMs} ms";
                _logger.AddNvp("HostManager", context, "bg.CONNECTIONSTATUS", "false", level: "WARN");
                _logger.Note("HostManager", context, reason, "WARN");
                return new HostReply(HostDelivery.NotSent, "", reason);
            }

            _logger.AddNvp("HostManager", context, "bg.CONNECTIONSTATUS", "true");

            try
            {
                await using NetworkStream stream = client.GetStream();
                using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(stream, leaveOpen: true);

                await writer.WriteLineAsync(packet.AsMemory(), timeoutCts.Token);
                string? response = await reader.ReadLineAsync(timeoutCts.Token);

                if (string.IsNullOrWhiteSpace(response))
                {
                    return NoResponse(context, "Host closed the connection without answering");
                }

                return new HostReply(HostDelivery.Answered, response, "");
            }
            catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return NoResponse(context, ex is OperationCanceledException
                    ? $"No host response within {_options.ConnectionTimeoutMs} ms"
                    : $"Connection dropped mid-transaction: {ex.Message}");
            }
        }

        private HostReply NoResponse(ProxyTransactionContext context, string reason)
        {
            _logger.Note("HostManager", context, $"{reason}. Outcome unknown, a real terminal would send a 0400 reversal now.", "WARN");
            _logger.AddNvp("HostManager", context, "bg.REVERSALREQUIRED", "true", level: "WARN");
            return new HostReply(HostDelivery.NoResponse, "", reason);
        }

        /// <summary>Builds the response the terminal uses when the host never answered.</summary>
        public static Dictionary<string, string> BuildUnavailableResponse(string reason) => new(StringComparer.OrdinalIgnoreCase)
        {
            ["cg.HOSTRESPCODE"] = ResponseCodes.IssuerUnavailable,
            ["bg.APPROVEDFLAG"] = "false",
            ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["sg.RESPONSEREASON"] = reason
        };
    }
}
