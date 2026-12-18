using System.Text.Json;

namespace Omega
{
    /// <summary>
    /// The bits a real terminal keeps in non-volatile memory: sequence numbers, the open batch
    /// and the store-and-forward queue. Saved as a small JSON file per terminal so a reboot
    /// doesn't reset the STAN (the host would start flagging duplicates) or lose offline sales.
    /// </summary>
    public sealed class OmegaStateStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private readonly object _lock = new();
        private readonly string? _filePath;

        public OmegaStateStore(string terminalId, string? directory)
        {
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
                string safeName = string.Concat(terminalId.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_'));
                _filePath = Path.Combine(directory, $"omega-state-{safeName}.json");
            }

            State = Load();
        }

        public static string DefaultDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "POS-SIM", "State");

        public OmegaState State { get; }

        public string? FilePath => _filePath;

        /// <summary>Run a change against the state and save it straight after, under one lock.</summary>
        public T Update<T>(Func<OmegaState, T> change)
        {
            lock (_lock)
            {
                T result = change(State);
                Save();
                return result;
            }
        }

        public void Update(Action<OmegaState> change) => Update(state => { change(state); return 0; });

        public T Read<T>(Func<OmegaState, T> read)
        {
            lock (_lock)
            {
                return read(State);
            }
        }

        private OmegaState Load()
        {
            if (_filePath is null || !File.Exists(_filePath))
            {
                return new OmegaState();
            }

            try
            {
                return JsonSerializer.Deserialize<OmegaState>(File.ReadAllText(_filePath)) ?? new OmegaState();
            }
            catch (JsonException)
            {
                // Corrupt file. Keep a copy for troubleshooting and start clean.
                File.Copy(_filePath, _filePath + ".corrupt", overwrite: true);
                return new OmegaState();
            }
        }

        private void Save()
        {
            if (_filePath is null) return;

            // Write to a temp file then swap, so a crash mid-write can't leave half a JSON file behind.
            string temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(State, JsonOptions));
            File.Move(temp, _filePath, overwrite: true);
        }
    }

    public sealed class OmegaState
    {
        public string SequenceDate { get; set; } = "";
        public int LastTrsNum { get; set; } = OmegaLogger.DefaultTrsNumBase;
        public int LastStan { get; set; }
        public int BatchNumber { get; set; } = 1;
        public List<BatchEntry> OpenBatch { get; set; } = new();
        public List<SafEntry> SafQueue { get; set; } = new();
    }

    public sealed class BatchEntry
    {
        public string TrsId { get; set; } = "";
        public int TrsNum { get; set; }
        public int Stan { get; set; }
        public decimal Amount { get; set; }
        public string Tender { get; set; } = "";
        public bool Offline { get; set; }
        public DateTime TimestampUtc { get; set; }
    }

    public sealed class SafEntry
    {
        public string TrsId { get; set; } = "";
        public int TrsNum { get; set; }
        public int Stan { get; set; }
        public decimal Amount { get; set; }
        public DateTime QueuedAtUtc { get; set; }
        public int Attempts { get; set; }

        /// <summary>The 0220 advice exactly as it'll be sent. Already has card data in it, same as a real SAF file.</summary>
        public Dictionary<string, string> Packet { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
