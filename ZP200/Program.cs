using System.Globalization;
using System.Net;
using System.Net.Sockets;
using POS.Shared;

namespace ZP200
{
    internal static class Program
    {
        private static readonly Random Rng = new();
        private static int _approvalRate;
        private static decimal _declineAbove;

        private static async Task Main()
        {
            string host = Environment.GetEnvironmentVariable("ZP200_HOST") ?? "127.0.0.1";
            int port = ReadInt("ZP200_PORT", 9100);
            _approvalRate = Math.Clamp(ReadInt("ZP200_APPROVAL_RATE", 50), 0, 100);
            _declineAbove = ReadDecimal("ZP200_DECLINE_ABOVE", 5000m);

            using var listener = new TcpListener(IPAddress.Parse(host), port);
            listener.Start();
            using var controlListener = new TcpListener(IPAddress.Loopback, PosRegisterControl.Zp200ControlPort);
            controlListener.Start();
            _ = Task.Run(() => ControlLoopAsync(controlListener));

            Console.Title = "ZP200 Host Simulator";
            Console.WriteLine($"ZP200 listening on {host}:{port}");
            Console.WriteLine($"Approval rate: {_approvalRate}% | Decline above: {_declineAbove:0.00}");
            Console.WriteLine($"Control listener: 127.0.0.1:{PosRegisterControl.Zp200ControlPort}");

            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        private static async Task HandleClientAsync(TcpClient client)
        {
            await using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };

            string? packet = await reader.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(packet))
            {
                return;
            }

            Dictionary<string, string> request = NvpPacket.Parse(packet);
            Dictionary<string, string> response = BuildResponse(request, Volatile.Read(ref _approvalRate), _declineAbove);
            await writer.WriteLineAsync(NvpPacket.Serialize(response));
        }

        private static async Task ControlLoopAsync(TcpListener listener)
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => HandleControlClientAsync(client));
            }
        }

        private static async Task HandleControlClientAsync(TcpClient client)
        {
            using (client)
            await using (NetworkStream stream = client.GetStream())
            using (var reader = new StreamReader(stream, leaveOpen: true))
            using (var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true })
            {
                string? command = await reader.ReadLineAsync();
                if (string.IsNullOrWhiteSpace(command)) return;

                string[] parts = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[0].Equals("SET_APPROVAL_RATE", StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[1], out int rate))
                {
                    int updatedRate = Math.Clamp(rate, 0, 100);
                    Volatile.Write(ref _approvalRate, updatedRate);
                    Console.WriteLine($"Approval rate changed live: {updatedRate}%");
                    await writer.WriteLineAsync($"ZP200:APPROVAL_RATE:{updatedRate}");
                    return;
                }

                if (parts.Length == 1 && parts[0].Equals("STATUS", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync($"ZP200:RUNNING|APPROVAL_RATE:{Volatile.Read(ref _approvalRate)}");
                    return;
                }

                await writer.WriteLineAsync("ZP200:INVALID_CONTROL_COMMAND");
            }
        }

        private static Dictionary<string, string> BuildResponse(
            Dictionary<string, string> request,
            int approvalRate,
            decimal declineAbove)
        {
            decimal amount = ReadAmount(request.GetValueOrDefault("am.AMOUNT", "0"));
            int trsNum = int.TryParse(request.GetValueOrDefault("ng.TRSNUM", "0"), out int parsedTrsNum)
                ? parsedTrsNum
                : 0;

            bool approved;
            string responseCode;
            string reason;

            if (amount <= 0)
            {
                approved = false;
                responseCode = "13";
                reason = "Invalid amount";
            }
            else if (amount > declineAbove)
            {
                approved = false;
                responseCode = "61";
                reason = "Amount exceeds simulated host limit";
            }
            else
            {
                approved = Rng.Next(100) < approvalRate;
                responseCode = approved ? "00" : "05";
                reason = approved ? "Approved" : "Do not honor";
            }

            string authCode = approved ? Rng.Next(100000, 999999).ToString(CultureInfo.InvariantCulture) : "";
            string hostRef = $"ZP{DateTime.UtcNow:yyyyMMddHHmmss}{trsNum:0000}";

            Console.WriteLine($"{DateTime.Now:HH:mm:ss} TRS#{trsNum} {amount:0.00} -> {responseCode} {reason}");

            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sg.TRSID"] = request.GetValueOrDefault("sg.TRSID", ""),
                ["ng.TRSNUM"] = trsNum.ToString(CultureInfo.InvariantCulture),
                ["cg.HOSTRESPCODE"] = responseCode,
                ["sg.HOSTAUTHCODE"] = authCode,
                ["sg.HOSTREFNUM"] = hostRef,
                ["bg.APPROVEDFLAG"] = approved.ToString().ToLowerInvariant(),
                ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o"),
                ["sg.RESPONSEREASON"] = reason,
                ["sg.MTI"] = "0210"
            };
        }

        private static int ReadInt(string name, int fallback)
        {
            return int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;
        }

        private static decimal ReadDecimal(string name, decimal fallback)
        {
            return decimal.TryParse(
                Environment.GetEnvironmentVariable(name),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out decimal value)
                ? value
                : fallback;
        }

        private static decimal ReadAmount(string value)
        {
            return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount)
                ? amount
                : 0m;
        }
    }
}
