using System.Net;
using System.Net.Sockets;
using System.Text;
using POS.Shared;

namespace POS_SIM
{
    internal static class RegisterControlServer
    {
        private const int MaxRegisters = 4;
        private static readonly object Sync = new();
        private static readonly List<TerminalForm> Registers = new();
        private static TcpListener? _listener;
        private static int _pendingLaunches;

        public static void Register(TerminalForm register)
        {
            lock (Sync)
            {
                Registers.Add(register);
                if (_listener is not null) return;

                _listener = new TcpListener(IPAddress.Loopback, PosRegisterControl.RegisterControlPort);
                _listener.Start();
                _ = Task.Run(AcceptLoopAsync);
            }
        }

        public static void Unregister(TerminalForm register)
        {
            lock (Sync)
            {
                Registers.Remove(register);
            }
        }

        private static async Task AcceptLoopAsync()
        {
            while (true)
            {
                try
                {
                    TcpClient client = await _listener!.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleClientAsync(client));
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    return;
                }
            }
        }

        private static async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            await using (NetworkStream stream = client.GetStream())
            using (var reader = new StreamReader(stream, leaveOpen: true))
            using (var writer = new StreamWriter(stream, leaveOpen: true) { AutoFlush = true })
            {
                while (true)
                {
                    string? command = await reader.ReadLineAsync();
                    if (string.IsNullOrWhiteSpace(command)) return;
                    await writer.WriteLineAsync(await ExecuteAsync(command.Trim()));
                }
            }
        }

        private static async Task<string> ExecuteAsync(string command)
        {
            TerminalForm? register;
            lock (Sync)
            {
                Registers.RemoveAll(form => form.IsDisposed);
                register = Registers.FirstOrDefault();
            }

            if (register is null) return "REGISTER:NOT_RUNNING";

            switch (command.ToUpperInvariant())
            {
                case "PING":
                    return "PONG";
                case "STATUS":
                    lock (Sync) return $"REGISTER:RUNNING|COUNT:{Registers.Count}";
                case "REBOOT":
                    await RunOnUiThreadAsync(register, register.RebootInPlace);
                    return "REGISTER:REBOOTED";
                case "REFRESH_PRODUCTS":
                    await RunOnUiThreadAsync(register, register.RefreshProductCatalog);
                    return "REGISTER:PRODUCT_CATALOG_REFRESHED";
                case "RUN_ANOTHER_SIM":
                    lock (Sync)
                    {
                        if (Registers.Count + _pendingLaunches >= MaxRegisters)
                            return "REGISTER:MAX_SIMULATORS_REACHED";
                        _pendingLaunches++;
                    }

                    try
                    {
                        await RunOnUiThreadAsync(register, () =>
                        {
                            var next = new TerminalForm { StartPosition = FormStartPosition.Manual };
                            int registerNumber;
                            lock (Sync) registerNumber = Registers.Count;
                            next.Location = new Point(35 + (registerNumber * 26), 35 + (registerNumber * 26));
                            next.Show();
                        });
                        return "REGISTER:ADDITIONAL_SIM_STARTED";
                    }
                    finally
                    {
                        lock (Sync) _pendingLaunches--;
                    }
                default:
                    return $"REGISTER:UNKNOWN_CMD:{command}";
            }
        }

        private static Task RunOnUiThreadAsync(TerminalForm register, Action action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            register.BeginInvoke(new Action(() =>
            {
                try
                {
                    action();
                    completion.SetResult();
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
