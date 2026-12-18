using System.Net;
using System.Net.Sockets;
using POS.Shared;

namespace POS_SIM
{
    /// <summary>
    /// Owns the open registers (lanes 1 to 4) and the localhost control port the Management Console talks to.
    /// One command per line, one reply per line.
    /// </summary>
    internal static class RegisterControlServer
    {
        private const int MaxRegisters = 4;
        private static readonly object Sync = new();
        private static readonly List<TerminalForm> Registers = new();
        private static TcpListener? _listener;

        /// <summary>Opens the next free lane. Returns null if all four are open.</summary>
        public static TerminalForm? OpenRegister()
        {
            int lane;
            lock (Sync)
            {
                Registers.RemoveAll(form => form.IsDisposed);
                if (Registers.Count >= MaxRegisters) return null;

                // Lowest free lane number, so closing lane 2 and opening a new one gives you lane 2 again.
                lane = Enumerable.Range(1, MaxRegisters).First(n => Registers.All(r => r.LaneNumber != n));
            }

            var register = new TerminalForm(lane);
            if (lane > 1)
            {
                register.StartPosition = FormStartPosition.Manual;
                register.Location = new Point(35 + ((lane - 1) * 26), 35 + ((lane - 1) * 26));
            }

            lock (Sync)
            {
                Registers.Add(register);
                StartListenerIfNeeded();
            }

            register.Show();
            return register;
        }

        public static void Unregister(TerminalForm register)
        {
            bool last;
            lock (Sync)
            {
                Registers.Remove(register);
                Registers.RemoveAll(form => form.IsDisposed);
                last = Registers.Count == 0;
            }

            if (last)
            {
                _listener?.Stop();
                Application.ExitThread();
            }
        }

        private static void StartListenerIfNeeded()
        {
            if (_listener is not null) return;

            try
            {
                _listener = new TcpListener(IPAddress.Loopback, PosRegisterControl.RegisterControlPort);
                _listener.Start();
                _ = Task.Run(AcceptLoopAsync);
            }
            catch (SocketException ex)
            {
                // Another copy of the register already has the port. The register still works, just without remote control.
                PosLogger.Warn("CONTROL", $"Control port {PosRegisterControl.RegisterControlPort} unavailable: {ex.SocketErrorCode}");
                _listener = null;
            }
        }

        private static async Task AcceptLoopAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await _listener!.AcceptTcpClientAsync();
                }
                catch (Exception ex) when (ex is ObjectDisposedException or SocketException or InvalidOperationException)
                {
                    return;
                }

                _ = Task.Run(() => HandleClientAsync(client));
            }
        }

        private static async Task HandleClientAsync(TcpClient client)
        {
            try
            {
                using (client)
                await using (NetworkStream stream = client.GetStream())
                using (var reader = new StreamReader(stream, leaveOpen: true))
                using (var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true })
                {
                    while (true)
                    {
                        string? command = await reader.ReadLineAsync();
                        if (command is null) return;
                        if (string.IsNullOrWhiteSpace(command)) continue;

                        string reply;
                        try
                        {
                            reply = await ExecuteAsync(command.Trim());
                        }
                        catch (Exception ex)
                        {
                            reply = $"REGISTER:ERROR:{ex.Message.Replace('\n', ' ')}";
                        }

                        await writer.WriteLineAsync(reply);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                // Console disconnected.
            }
        }

        private static async Task<string> ExecuteAsync(string command)
        {
            List<TerminalForm> registers;
            lock (Sync)
            {
                Registers.RemoveAll(form => form.IsDisposed);
                registers = Registers.OrderBy(r => r.LaneNumber).ToList();
            }

            if (registers.Count == 0) return "REGISTER:NOT_RUNNING";
            TerminalForm first = registers[0];

            switch (command.ToUpperInvariant())
            {
                case "PING":
                    return "PONG";

                case "STATUS":
                {
                    var lines = new List<string>();
                    foreach (var register in registers)
                    {
                        lines.Add(await OnUiThreadAsync(register, () => Task.FromResult(register.StatusLine())));
                    }

                    return $"REGISTER:RUNNING|COUNT:{registers.Count}|{string.Join(" ; ", lines)}";
                }

                case "REBOOT":
                    foreach (var register in registers)
                    {
                        await OnUiThreadAsync(register, () => { register.RebootInPlace(); return Task.FromResult(0); });
                    }

                    return "REGISTER:REBOOTED";

                case "REFRESH_PRODUCTS":
                    foreach (var register in registers)
                    {
                        await OnUiThreadAsync(register, () => { register.RefreshProductCatalog(); return Task.FromResult(0); });
                    }

                    return "REGISTER:PRODUCT_CATALOG_REFRESHED";

                case "CLOSE_BATCH":
                {
                    var results = new List<string>();
                    foreach (var register in registers)
                    {
                        results.Add(await OnUiThreadAsync(register, register.CloseBatchAsync));
                    }

                    return string.Join(" ; ", results);
                }

                case "FORWARD_SAF":
                {
                    var results = new List<string>();
                    foreach (var register in registers)
                    {
                        results.Add(await OnUiThreadAsync(register, register.ForwardSafAsync));
                    }

                    return string.Join(" ; ", results);
                }

                case "RUN_ANOTHER_SIM":
                {
                    TerminalForm? opened = await OnUiThreadAsync(first, () => Task.FromResult(OpenRegister()));
                    return opened is null
                        ? "REGISTER:MAX_SIMULATORS_REACHED"
                        : $"REGISTER:ADDITIONAL_SIM_STARTED|LANE:{opened.LaneNumber}|{opened.TerminalId}";
                }

                default:
                    return $"REGISTER:UNKNOWN_CMD:{command}";
            }
        }

        private static Task<T> OnUiThreadAsync<T>(Control control, Func<Task<T>> action)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            control.BeginInvoke(new Action(async () =>
            {
                try
                {
                    completion.SetResult(await action());
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            }));
            return completion.Task;
        }
    }
}
