using System.Net;
using System.Net.Sockets;
using POS.Shared;

namespace ZP200
{
    /// <summary>TCP front end for <see cref="Zp200Authorizer"/>. One line in, one line out, per connection.</summary>
    public sealed class Zp200Server : IAsyncDisposable
    {
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

        private readonly Zp200Authorizer _authorizer;
        private readonly TcpListener _listener;
        private readonly TcpListener? _controlListener;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<Task> _loops = new();

        /// <param name="port">Use 0 to let the OS pick a free port (handy in tests).</param>
        /// <param name="controlPort">Port for SET_APPROVAL_RATE / STATUS. Null turns it off.</param>
        public Zp200Server(Zp200Authorizer authorizer, IPAddress address, int port, int? controlPort = null)
        {
            _authorizer = authorizer;
            _listener = new TcpListener(address, port);
            _controlListener = controlPort is null ? null : new TcpListener(IPAddress.Loopback, controlPort.Value);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public void Start()
        {
            _listener.Start();
            _loops.Add(AcceptLoopAsync(_listener, HandleClientAsync));

            if (_controlListener is not null)
            {
                _controlListener.Start();
                _loops.Add(AcceptLoopAsync(_controlListener, HandleControlClientAsync));
            }
        }

        /// <summary>Accepts "localhost", "any" or a plain IP. The old code crashed on "localhost".</summary>
        public static IPAddress ResolveBindAddress(string? host) => host?.Trim().ToLowerInvariant() switch
        {
            null or "" or "localhost" => IPAddress.Loopback,
            "any" or "*" or "0.0.0.0" => IPAddress.Any,
            var text when IPAddress.TryParse(text, out IPAddress? parsed) => parsed,
            var text => throw new ArgumentException($"ZP200_HOST '{text}' isn't an IP address. Use an IP, 'localhost' or 'any'.")
        };

        private async Task AcceptLoopAsync(TcpListener listener, Func<TcpClient, CancellationToken, Task> handler)
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await handler(client, _stop.Token);
                        }
                        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
                        {
                            // Client went away. Nothing to do on a simulator.
                        }
                    }
                });
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken stopToken)
        {
            await using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
            timeout.CancelAfter(ReadTimeout);

            string? packet = await reader.ReadLineAsync(timeout.Token);
            if (string.IsNullOrWhiteSpace(packet)) return;

            var response = _authorizer.Handle(NvpPacket.Parse(packet));
            await writer.WriteLineAsync(NvpPacket.Serialize(response).AsMemory(), timeout.Token);
        }

        private async Task HandleControlClientAsync(TcpClient client, CancellationToken stopToken)
        {
            await using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            using var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
            timeout.CancelAfter(ReadTimeout);

            string? command = await reader.ReadLineAsync(timeout.Token);
            await writer.WriteLineAsync(HandleControlCommand(command));
        }

        public string HandleControlCommand(string? command)
        {
            string[] parts = (command ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 2 && parts[0].Equals("SET_APPROVAL_RATE", StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[1], out int rate))
            {
                _authorizer.ApprovalRate = rate;
                return $"ZP200:APPROVAL_RATE:{_authorizer.ApprovalRate}";
            }

            if (parts.Length == 1 && parts[0].Equals("STATUS", StringComparison.OrdinalIgnoreCase))
            {
                return $"ZP200:RUNNING|APPROVAL_RATE:{_authorizer.ApprovalRate}";
            }

            return "ZP200:INVALID_CONTROL_COMMAND";
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            _controlListener?.Stop();
            try
            {
                await Task.WhenAll(_loops);
            }
            catch (OperationCanceledException)
            {
            }

            _stop.Dispose();
        }
    }
}
