using System.Globalization;
using POS.Shared;

namespace ZP200
{
    /// <summary>
    /// The host's brain, with no sockets in it so it can be tested on its own.
    /// Handles 0200 authorizations, 0220 store-and-forward advices and 0500 batch reconciliation.
    /// </summary>
    public sealed class Zp200Authorizer
    {
        private readonly object _lock = new();
        private readonly Func<int, int> _nextRandom;
        private readonly Dictionary<string, DateTime> _seen = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BatchTally> _batches = new(StringComparer.OrdinalIgnoreCase);
        private int _approvalRate;

        /// <param name="approvalRate">Percent of normal sales that get approved (0 to 100).</param>
        /// <param name="declineAbove">Anything over this gets a 61.</param>
        /// <param name="nextRandom">Returns 0..max-1. Swap it in tests to make approvals predictable.</param>
        public Zp200Authorizer(int approvalRate = 50, decimal declineAbove = 5000m, Func<int, int>? nextRandom = null)
        {
            _approvalRate = Math.Clamp(approvalRate, 0, 100);
            DeclineAbove = declineAbove;
            _nextRandom = nextRandom ?? Random.Shared.Next;
        }

        public int ApprovalRate
        {
            get => Volatile.Read(ref _approvalRate);
            set => Volatile.Write(ref _approvalRate, Math.Clamp(value, 0, 100));
        }

        public decimal DeclineAbove { get; }

        /// <summary>Lets callers print one line per message without owning the console.</summary>
        public event Action<string>? Logged;

        public Dictionary<string, string> Handle(IReadOnlyDictionary<string, string> request)
        {
            string mti = request.GetValueOrDefault("sg.MTI", "0200");
            return mti switch
            {
                "0220" => HandleAdvice(request),
                "0500" => HandleReconciliation(request),
                _ => HandleAuthorization(request)
            };
        }

        private Dictionary<string, string> HandleAuthorization(IReadOnlyDictionary<string, string> request)
        {
            decimal amount = Money.ParseWireOrZero(request.GetValueOrDefault("am.AMOUNT"));
            string code;
            string reason;

            lock (_lock)
            {
                if (!TryMarkSeen(request))
                {
                    code = "94";
                    reason = "Duplicate transmission";
                }
                else if (amount <= 0)
                {
                    code = "13";
                    reason = "Invalid amount";
                }
                else if (amount > DeclineAbove)
                {
                    code = "61";
                    reason = "Amount exceeds simulated host limit";
                }
                else if (_nextRandom(100) < ApprovalRate)
                {
                    code = "00";
                    reason = "Approved";
                    Tally(request).Add(amount);
                }
                else
                {
                    code = "05";
                    reason = "Do not honor";
                }
            }

            bool approved = code == "00";
            string authCode = approved ? _nextRandom(900000).ToString("000000", CultureInfo.InvariantCulture) : "";
            Log(request, amount, code, reason);
            return BuildResponse(request, "0210", code, reason, approved, authCode);
        }

        private Dictionary<string, string> HandleAdvice(IReadOnlyDictionary<string, string> request)
        {
            decimal amount = Money.ParseWireOrZero(request.GetValueOrDefault("am.AMOUNT"));
            string code;
            string reason;

            lock (_lock)
            {
                if (!TryMarkSeen(request))
                {
                    // The terminal resent something we already booked (it crashed before saving our answer). Don't count it twice.
                    code = "94";
                    reason = "Advice already received";
                }
                else if (amount <= 0)
                {
                    code = "13";
                    reason = "Invalid amount";
                }
                else
                {
                    // An advice isn't a question. The terminal already gave the customer their goods. We just book it.
                    code = "00";
                    reason = "Advice accepted";
                    Tally(request).Add(amount);
                }
            }

            Log(request, amount, code, reason);
            return BuildResponse(request, "0230", code, reason, code == "00", "");
        }

        private Dictionary<string, string> HandleReconciliation(IReadOnlyDictionary<string, string> request)
        {
            string key = BatchKey(request);
            int terminalCount = int.TryParse(request.GetValueOrDefault("ng.CARDCOUNT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1;
            decimal terminalTotal = Money.ParseWireOrZero(request.GetValueOrDefault("am.CARDTOTAL"));

            int hostCount;
            decimal hostTotal;
            bool balanced;

            lock (_lock)
            {
                _batches.TryGetValue(key, out BatchTally? tally);
                hostCount = tally?.Count ?? 0;
                hostTotal = tally?.Total ?? 0m;
                balanced = hostCount == terminalCount && hostTotal == terminalTotal;
                if (balanced)
                {
                    _batches.Remove(key);
                }
            }

            string code = balanced ? "00" : "95";
            string reason = balanced ? "Batch in balance" : "Reconcile error, totals don't match";
            Logged?.Invoke($"{DateTime.Now:HH:mm:ss} 0500 {key} terminal {terminalCount}/{Money.ToWire(terminalTotal)} host {hostCount}/{Money.ToWire(hostTotal)} -> {code}");

            var response = BuildResponse(request, "0510", code, reason, balanced, "");
            response["sg.BATCHID"] = request.GetValueOrDefault("sg.BATCHID", "");
            response["ng.HOSTCARDCOUNT"] = hostCount.ToString(CultureInfo.InvariantCulture);
            response["am.HOSTCARDTOTAL"] = Money.ToWire(hostTotal);
            return response;
        }

        /// <summary>Same terminal + STAN + date twice means a resend. Returns false if we've seen it.</summary>
        private bool TryMarkSeen(IReadOnlyDictionary<string, string> request)
        {
            string stan = request.GetValueOrDefault("ng.STAN", "");
            if (stan.Length == 0) return true; // old style packet, nothing to match on

            string key = $"{request.GetValueOrDefault("sg.TERMINALID", "")}|{stan}|{request.GetValueOrDefault("dg.TRSDATE", "")}";
            if (_seen.ContainsKey(key)) return false;

            // Keep the list from growing forever. A day is plenty for a simulator.
            if (_seen.Count > 50_000)
            {
                DateTime cutoff = DateTime.UtcNow.AddDays(-1);
                foreach (var old in _seen.Where(pair => pair.Value < cutoff).Select(pair => pair.Key).ToList())
                {
                    _seen.Remove(old);
                }
            }

            _seen[key] = DateTime.UtcNow;
            return true;
        }

        private BatchTally Tally(IReadOnlyDictionary<string, string> request)
        {
            string key = BatchKey(request);
            if (!_batches.TryGetValue(key, out BatchTally? tally))
            {
                tally = new BatchTally();
                _batches[key] = tally;
            }

            return tally;
        }

        private static string BatchKey(IReadOnlyDictionary<string, string> request) =>
            $"{request.GetValueOrDefault("sg.TERMINALID", "?")}/{request.GetValueOrDefault("sg.BATCHID", "?")}";

        private void Log(IReadOnlyDictionary<string, string> request, decimal amount, string code, string reason)
        {
            string mti = request.GetValueOrDefault("sg.MTI", "0200");
            string terminal = request.GetValueOrDefault("sg.TERMINALID", "?");
            string trs = request.GetValueOrDefault("ng.TRSNUM", "?");
            Logged?.Invoke($"{DateTime.Now:HH:mm:ss} {mti} {terminal} TRS#{trs} {Money.ToWire(amount)} -> {code} {reason}");
        }

        private static Dictionary<string, string> BuildResponse(
            IReadOnlyDictionary<string, string> request, string mti, string code, string reason, bool approved, string authCode)
        {
            string trsNum = request.GetValueOrDefault("ng.TRSNUM", "0");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sg.MTI"] = mti,
                ["sg.TRSID"] = request.GetValueOrDefault("sg.TRSID", ""),
                ["ng.TRSNUM"] = trsNum,
                ["ng.STAN"] = request.GetValueOrDefault("ng.STAN", ""),
                ["cg.HOSTRESPCODE"] = code,
                ["sg.HOSTAUTHCODE"] = authCode,
                ["sg.HOSTREFNUM"] = $"ZP{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{trsNum}",
                ["bg.APPROVEDFLAG"] = approved ? "true" : "false",
                ["dg.RESPTIMESTAMP"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["sg.RESPONSEREASON"] = reason
            };
        }

        private sealed class BatchTally
        {
            public int Count { get; private set; }
            public decimal Total { get; private set; }

            public void Add(decimal amount)
            {
                Count++;
                Total += amount;
            }
        }
    }
}
