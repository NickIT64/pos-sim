using System.Globalization;

namespace POS.Shared
{
    /// <summary>
    /// Anything that goes over the wire or into a log uses these, never the PC's culture.
    /// On a Bosnian/Serbian Windows locale "1.49" turns into "1,49", and the host side
    /// was reading that back as 149. Took a while to spot.
    /// </summary>
    public static class Money
    {
        public static string ToWire(decimal amount) =>
            decimal.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

        public static bool TryParseWire(string? value, out decimal amount) =>
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out amount);

        public static decimal ParseWireOrZero(string? value) =>
            TryParseWire(value, out decimal amount) ? amount : 0m;

        /// <summary>
        /// For text boxes the cashier types into. Accepts both "1.49" and "1,49"
        /// so it works no matter what locale the PC is set to.
        /// </summary>
        public static bool TryParseUserInput(string? value, out decimal amount)
        {
            amount = 0m;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string normalized = value.Trim().Replace(" ", "");
            int lastComma = normalized.LastIndexOf(',');
            int lastDot = normalized.LastIndexOf('.');

            // Whichever separator comes last is the decimal one, the other is grouping.
            if (lastComma > lastDot)
            {
                normalized = normalized.Replace(".", "").Replace(',', '.');
            }
            else
            {
                normalized = normalized.Replace(",", "");
            }

            return TryParseWire(normalized, out amount);
        }

        /// <summary>Display format for screens and receipts. Same output on every PC.</summary>
        public static string Display(decimal amount) =>
            "$" + decimal.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", CultureInfo.InvariantCulture);
    }
}
