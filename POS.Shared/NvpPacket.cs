using System;
using System.Collections.Generic;
using System.Linq;

namespace POS.Shared
{
    public static class NvpPacket
    {
        private const char PairSeparator = '|';

        public static string Serialize(IReadOnlyDictionary<string, string> values)
        {
            return string.Join(PairSeparator, values.Select(pair =>
                $"{Escape(pair.Key)}={Escape(pair.Value)}"));
        }

        public static Dictionary<string, string> Parse(string packet)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(packet))
            {
                return values;
            }

            foreach (string part in packet.Split(PairSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                int separatorIndex = part.IndexOf('=');
                if (separatorIndex <= 0)
                {
                    continue;
                }

                string key = Unescape(part[..separatorIndex]);
                string value = Unescape(part[(separatorIndex + 1)..]);
                values[key] = value;
            }

            return values;
        }

        public static string Describe(params KeyValuePair<string, string>[] values)
        {
            return Serialize(values.ToDictionary(pair => pair.Key, pair => pair.Value));
        }

        private static string Escape(string value)
        {
            return Uri.EscapeDataString(value ?? string.Empty);
        }

        private static string Unescape(string value)
        {
            return Uri.UnescapeDataString(value ?? string.Empty);
        }
    }
}
