namespace Omega
{
    public sealed class OmegaNvpStore
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, Dictionary<string, string>> _transactionStores =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _globalStore =
            new(StringComparer.OrdinalIgnoreCase);

        public void AddNvp(string trsId, string key, string value)
        {
            lock (_lock)
            {
                GetOrCreateTransactionStore(trsId)[key] = value;
            }
        }

        public void AddMulti(string trsId, IEnumerable<KeyValuePair<string, string>> pairs)
        {
            lock (_lock)
            {
                var store = GetOrCreateTransactionStore(trsId);
                foreach (var pair in pairs)
                {
                    store[pair.Key] = pair.Value;
                }
            }
        }

        public bool DelNvp(string trsId, string key)
        {
            lock (_lock)
            {
                return GetOrCreateTransactionStore(trsId).Remove(key);
            }
        }

        public string? GetNvp(string trsId, string key)
        {
            lock (_lock)
            {
                return GetOrCreateTransactionStore(trsId).TryGetValue(key, out string? value)
                    ? value
                    : null;
            }
        }

        public IReadOnlyDictionary<string, string> GetMulti(string trsId, IEnumerable<string> keys)
        {
            lock (_lock)
            {
                var store = GetOrCreateTransactionStore(trsId);
                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                {
                    if (store.TryGetValue(key, out string? value))
                    {
                        result[key] = value;
                    }
                }

                return result;
            }
        }

        /// <summary>
        /// Drops a finished transaction's NVPs. Before this existed the store just kept every
        /// transaction forever, so a register left running all day slowly ate memory.
        /// </summary>
        public bool ForgetTransaction(string trsId)
        {
            lock (_lock)
            {
                return _transactionStores.Remove(trsId);
            }
        }

        public int OpenTransactionCount
        {
            get
            {
                lock (_lock)
                {
                    return _transactionStores.Count;
                }
            }
        }

        public void GAddNvp(string key, string value)
        {
            lock (_lock)
            {
                _globalStore[key] = value;
            }
        }

        public void GAddMulti(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            lock (_lock)
            {
                foreach (var pair in pairs)
                {
                    _globalStore[pair.Key] = pair.Value;
                }
            }
        }

        public bool GDelNvp(string key)
        {
            lock (_lock)
            {
                return _globalStore.Remove(key);
            }
        }

        public string? GGetNvp(string key)
        {
            lock (_lock)
            {
                return _globalStore.TryGetValue(key, out string? value) ? value : null;
            }
        }

        public IReadOnlyDictionary<string, string> GGetMulti(IEnumerable<string> keys)
        {
            lock (_lock)
            {
                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                {
                    if (_globalStore.TryGetValue(key, out string? value))
                    {
                        result[key] = value;
                    }
                }

                return result;
            }
        }

        private Dictionary<string, string> GetOrCreateTransactionStore(string trsId)
        {
            if (!_transactionStores.TryGetValue(trsId, out Dictionary<string, string>? store))
            {
                store = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _transactionStores[trsId] = store;
            }

            return store;
        }
    }
}
