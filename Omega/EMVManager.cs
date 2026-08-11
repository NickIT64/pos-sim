namespace Omega
{
    public sealed class EMVManager
    {
        private readonly OmegaLogger _logger;

        private static readonly Dictionary<string, string> MandatoryDefaults = new(StringComparer.OrdinalIgnoreCase)
        {
            ["hm.EMV9F26"] = "D2F16C4A9B8E7310",
            ["hm.EMV9F27"] = "80",
            ["hm.EMV9F10"] = "06011203A0B800",
            ["hm.EMV9F37"] = "A1B2C3D4",
            ["hm.EMV9F36"] = "002A",
            ["hm.EMV82"] = "1800",
            ["hm.EMV84"] = "A0000000031010",
            ["co.EMV5F2A"] = "840",
            ["bo.EMV9F34"] = "true"
        };

        public EMVManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public void EnsureMandatoryTags(ProxyTransactionContext context)
        {
            foreach (var tag in context.Request.Card.EmvTags)
            {
                _logger.AddNvp("EMVManager", context, tag.Key, tag.Value);
            }

            foreach (var tag in MandatoryDefaults)
            {
                string? existing = _logger.GetNvp("EMVManager", context, tag.Key);
                if (existing is null)
                {
                    _logger.AddNvp("EMVManager", context, tag.Key, tag.Value);
                }
            }
        }
    }
}
