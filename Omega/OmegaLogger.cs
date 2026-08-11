namespace Omega
{
    public sealed class OmegaLogger
    {
        public const int DefaultTrsNumBase = 1_000_000;

        private readonly object _lock = new();
        private readonly OmegaNvpStore _store;
        private readonly string _filePath;

        public OmegaLogger(OmegaNvpStore store, string? logDirectory = null)
        {
            _store = store;
            string directory = logDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "POS-SIM",
                "Logs");

            Directory.CreateDirectory(directory);
            _filePath = Path.Combine(directory, $"Omega-Log-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
        }

        public string FilePath => _filePath;

        public OmegaNvpStore Store => _store;

        public void AddNvp(string actor, ProxyTransactionContext context, string key, string value, string? displayValue = null, string level = "INFO")
        {
            _store.AddNvp(context.TrsId, key, value);
            context.Nvp[key] = value;
            Write(actor, "AddNVP", FormatPayload(key, displayValue ?? value), context, level);
        }

        public void AddMulti(string actor, ProxyTransactionContext context, params KeyValuePair<string, string>[] pairs)
        {
            foreach (var pair in pairs)
            {
                _store.AddNvp(context.TrsId, pair.Key, pair.Value);
                context.Nvp[pair.Key] = pair.Value;
                Write(actor, "AddMulti", FormatPayload(pair.Key, pair.Value), context);
            }
        }

        public void DelNvp(string actor, ProxyTransactionContext context, string key)
        {
            _store.DelNvp(context.TrsId, key);
            context.Nvp.Remove(key);
            Write(actor, "DelNVP", FormatNvpKey(key), context, "WARN");
        }

        public string? GetNvp(string actor, ProxyTransactionContext context, string key)
        {
            string? value = _store.GetNvp(context.TrsId, key);
            string display = value is null ? "(missing)" : FormatDisplayValue(value);
            Write(actor, "GetNVP", $"{FormatNvpKey(key)} {display}", context);
            return value;
        }

        public IReadOnlyDictionary<string, string> GetMulti(
            string actor,
            ProxyTransactionContext context,
            params string[] keys)
        {
            var result = _store.GetMulti(context.TrsId, keys);
            foreach (string key in keys)
            {
                string display = result.TryGetValue(key, out string? value)
                    ? FormatDisplayValue(value)
                    : "(missing)";
                Write(actor, "GetMulti", $"{FormatNvpKey(key)} {display}", context);
            }

            return result;
        }

        public void GAddNvp(string actor, ProxyTransactionContext context, string key, string value)
        {
            _store.GAddNvp(key, value);
            Write(actor, "G'AddNVP", FormatPayload(key, value), context);
        }

        public void GAddMulti(string actor, ProxyTransactionContext context, params KeyValuePair<string, string>[] pairs)
        {
            foreach (var pair in pairs)
            {
                _store.GAddNvp(pair.Key, pair.Value);
                Write(actor, "G'AddMulti", FormatPayload(pair.Key, pair.Value), context);
            }
        }

        public void GDelNvp(string actor, ProxyTransactionContext context, string key)
        {
            _store.GDelNvp(key);
            Write(actor, "G'DelNVP", FormatNvpKey(key), context, "WARN");
        }

        public string? GGetNvp(string actor, ProxyTransactionContext context, string key)
        {
            string? value = _store.GGetNvp(key);
            string display = value is null ? "(missing)" : FormatDisplayValue(value);
            Write(actor, "G'GetNVP", $"{FormatNvpKey(key)} {display}", context);
            return value;
        }

        public IReadOnlyDictionary<string, string> GGetMulti(
            string actor,
            ProxyTransactionContext context,
            params string[] keys)
        {
            var result = _store.GGetMulti(keys);
            foreach (string key in keys)
            {
                string display = result.TryGetValue(key, out string? value)
                    ? FormatDisplayValue(value)
                    : "(missing)";
                Write(actor, "G'GetMulti", $"{FormatNvpKey(key)} {display}", context);
            }

            return result;
        }

        public void LogStartTransaction(string actor, ProxyTransactionContext context)
        {
            _store.AddNvp(context.TrsId, "sm.STARTTRAN", context.TrsNum.ToString());
            context.Nvp["sm.STARTTRAN"] = context.TrsNum.ToString();
            Write(actor, "AddNVP", $"smSTARTTRAN {context.TrsNum}", context);
        }

        private void Write(
            string actor,
            string function,
            string payload,
            ProxyTransactionContext context,
            string level = "INFO")
        {
            int step = context.NextLogStep();
            string entry =
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] [OMEGA] [{actor}] [{function}]  {payload} - ID {context.TrsId} ({step})";

            lock (_lock)
            {
                File.AppendAllText(_filePath, entry + Environment.NewLine);
            }
        }

        private static string FormatPayload(string key, string value)
        {
            return $"{FormatNvpKey(key)} ({FormatDisplayValue(value)})";
        }

        private static string FormatNvpKey(string key)
        {
            int dot = key.IndexOf('.');
            return dot <= 0 ? key : string.Concat(key.AsSpan(0, dot), key.AsSpan(dot + 1));
        }

        private static string FormatDisplayValue(string value)
        {
            if (bool.TryParse(value, out bool parsed))
            {
                return parsed ? "True" : "False";
            }

            return Clean(value);
        }

        private static string Clean(string value)
        {
            return (value ?? string.Empty)
                .Replace("\r\n", " ")
                .Replace("\n", " ")
                .Replace("\r", " ");
        }
    }
}
