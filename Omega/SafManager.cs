using System.Globalization;
using POS.Shared;

namespace Omega
{
    /// <summary>
    /// Store-and-forward. When the host can't be reached and the sale is under the floor limit,
    /// the terminal approves it on its own (response Y3) and keeps a 0220 advice to send later.
    /// The queue is saved to disk, so pulling the plug on the register doesn't lose the money.
    /// </summary>
    public sealed class SafManager
    {
        private readonly OmegaLogger _logger;
        private readonly OmegaStateStore _state;
        private readonly HostManager _hostManager;
        private readonly SemaphoreSlim _forwardLock = new(1, 1);

        public SafManager(OmegaLogger logger, OmegaStateStore state, HostManager hostManager)
        {
            _logger = logger;
            _state = state;
            _hostManager = hostManager;
        }

        public int PendingCount => _state.Read(state => state.SafQueue.Count);

        public decimal PendingTotal => _state.Read(state => state.SafQueue.Sum(e => e.Amount));

        public void Enqueue(ProxyTransactionContext context, IReadOnlyDictionary<string, string> originalPacket)
        {
            var advice = new Dictionary<string, string>(originalPacket, StringComparer.OrdinalIgnoreCase)
            {
                ["sg.MTI"] = "0220",
                ["cg.ORIGRESPCODE"] = ResponseCodes.OfflineApproved,
                ["bg.SAFADVICE"] = "true"
            };

            // PCI DSS says no keeping full track data after authorization, and this counts.
            // PAN and expiry are enough for an advice.
            advice.Remove("sm.TRACK2");

            int depth = _state.Update(state =>
            {
                state.SafQueue.Add(new SafEntry
                {
                    TrsId = context.TrsId,
                    TrsNum = context.TrsNum,
                    Stan = context.Stan,
                    Amount = context.Request.Amount,
                    QueuedAtUtc = DateTime.UtcNow,
                    Packet = advice
                });
                return state.SafQueue.Count;
            });

            _logger.AddNvp("SafManager", context, "bg.SAFQUEUED", "true");
            _logger.AddNvp("SafManager", context, "ng.SAFDEPTH", depth.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Sends queued advices oldest first. Stops at the first one the host can't take,
        /// so the order is kept. Returns how many went through.
        /// </summary>
        public async Task<int> ForwardAsync(CancellationToken cancellationToken = default)
        {
            if (PendingCount == 0) return 0;

            await _forwardLock.WaitAsync(cancellationToken);
            try
            {
                int forwarded = 0;
                while (true)
                {
                    SafEntry? next = _state.Read(state => state.SafQueue.FirstOrDefault());
                    if (next is null) break;

                    var context = new ProxyTransactionContext { TrsId = next.TrsId, TrsNum = next.TrsNum, Stan = next.Stan };
                    _state.Update(_ => next.Attempts++);
                    _logger.Note("SafManager", context, $"Forwarding SAF advice TRS# {next.TrsNum} {Money.ToWire(next.Amount)} (attempt {next.Attempts})");

                    HostReply reply = await _hostManager.SendAsync(context, NvpPacket.Serialize(next.Packet), cancellationToken);
                    if (reply.Delivery != HostDelivery.Answered)
                    {
                        _logger.Note("SafManager", context, $"Host still down, {PendingCount} advice(s) stay queued", "WARN");
                        break;
                    }

                    var response = NvpPacket.Parse(reply.Packet);
                    string code = response.GetValueOrDefault("cg.HOSTRESPCODE", "");

                    // 00 = host booked it. 94 = host already had it (we resent after a crash). Both mean done.
                    if (code is ResponseCodes.Approved or ResponseCodes.Duplicate)
                    {
                        _state.Update(state => state.SafQueue.RemoveAll(e => e.TrsId == next.TrsId));
                        _logger.Note("SafManager", context, $"SAF advice accepted by host (RC {code})");
                        forwarded++;
                        continue;
                    }

                    // Anything else: leave it queued so someone looks at it. Real terminals print a SAF report for these.
                    _logger.Note("SafManager", context, $"Host rejected SAF advice with RC {code}, left in queue", "ERROR");
                    break;
                }

                return forwarded;
            }
            finally
            {
                _forwardLock.Release();
            }
        }
    }
}
