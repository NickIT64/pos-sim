using System.Globalization;
using POS.Shared;

namespace ZP200
{
    internal static class Program
    {
        private static async Task Main()
        {
            string host = Environment.GetEnvironmentVariable("ZP200_HOST") ?? "127.0.0.1";
            int port = ReadInt("ZP200_PORT", 9100);
            int approvalRate = ReadInt("ZP200_APPROVAL_RATE", 50);
            decimal declineAbove = Money.TryParseWire(Environment.GetEnvironmentVariable("ZP200_DECLINE_ABOVE"), out decimal limit) ? limit : 5000m;

            var authorizer = new Zp200Authorizer(approvalRate, declineAbove);
            authorizer.Logged += Console.WriteLine;

            await using var server = new Zp200Server(authorizer, Zp200Server.ResolveBindAddress(host), port, PosRegisterControl.Zp200ControlPort);
            server.Start();

            Console.Title = "ZP200 Host Simulator";
            Console.WriteLine($"ZP200 listening on {host}:{server.Port}");
            Console.WriteLine($"Approval rate: {authorizer.ApprovalRate}% | Decline above: {Money.ToWire(declineAbove)}");
            Console.WriteLine($"Control listener: 127.0.0.1:{PosRegisterControl.Zp200ControlPort}");
            Console.WriteLine("Ctrl+C to stop.");

            var stopped = new TaskCompletionSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                stopped.TrySetResult();
            };

            await stopped.Task;
            Console.WriteLine("Stopping.");
        }

        private static int ReadInt(string name, int fallback) =>
            int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }
}
