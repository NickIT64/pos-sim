using System.Globalization;

namespace Omega
{
    /// <summary>
    /// Local card checks before anything goes to the host: BIN range, Luhn, expiry.
    /// Same stuff a real EPS does so it doesn't waste a host round trip on garbage.
    /// </summary>
    public sealed class CardManager
    {
        private readonly OmegaLogger _logger;

        public CardManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public bool ValidateCard(ProxyTransactionContext context, out string responseCode, out string reason)
        {
            var card = context.Request.Card;

            // Full PAN and track 2 go into the transaction NVPs (the host needs them),
            // but the log file only ever sees the masked version.
            _logger.AddNvp("CardManager", context, "sm.PAN", card.Pan, MaskPan(card.Pan));
            _logger.AddNvp("CardManager", context, "dm.EXPDATE", card.ExpDate, "****");
            _logger.AddNvp("CardManager", context, "so.CARDHOLDERNAME", card.CardholderName);
            _logger.AddNvp("CardManager", context, "cm.CARDBRAND", DetectBrand(card.Pan) ?? card.CardBrand);
            _logger.AddNvp("CardManager", context, "bm.CARDPRESENT", "true");
            _logger.AddNvp("CardManager", context, "sm.TRACK2", card.EffectiveTrack2, MaskTrack2(card.EffectiveTrack2));
            _logger.AddNvp("CardManager", context, "co.POSENTRYMODE", context.Request.PosEntryMode);

            if (!IsValidLuhn(card.Pan))
            {
                return Fail(context, ResponseCodes.InvalidCard, "Invalid PAN format", out responseCode, out reason);
            }

            if (DetectBrand(card.Pan) is null)
            {
                return Fail(context, ResponseCodes.InvalidCard, "Unsupported BIN range", out responseCode, out reason);
            }

            if (!IsFutureExpiry(card.ExpDate, DateTime.UtcNow))
            {
                return Fail(context, ResponseCodes.ExpiredCard, "Expired card", out responseCode, out reason);
            }

            responseCode = ResponseCodes.Approved;
            reason = "Card validated";
            LogValidationResult(context, true, reason);
            return true;
        }

        private bool Fail(ProxyTransactionContext context, string code, string why, out string responseCode, out string reason)
        {
            responseCode = code;
            reason = why;
            LogValidationResult(context, false, why);
            return false;
        }

        private void LogValidationResult(ProxyTransactionContext context, bool valid, string reason)
        {
            _logger.AddNvp("CardManager", context, "bg.CARDVALID", valid.ToString().ToLowerInvariant());
            _logger.AddNvp("CardManager", context, "sg.RESPONSEREASON", reason);
        }

        /// <summary>Visa (4) and Mastercard (51-55 and the newer 2221-2720 range). Anything else is unsupported.</summary>
        public static string? DetectBrand(string pan)
        {
            if (string.IsNullOrEmpty(pan) || !pan.All(char.IsAsciiDigit)) return null;
            if (pan.StartsWith('4')) return "VISA";

            if (pan.Length >= 2 && int.TryParse(pan[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int two) && two is >= 51 and <= 55)
                return "MASTERCARD";

            if (pan.Length >= 4 && int.TryParse(pan[..4], NumberStyles.None, CultureInfo.InvariantCulture, out int four) && four is >= 2221 and <= 2720)
                return "MASTERCARD";

            return null;
        }

        /// <summary>Card is good through the last day of its expiry month.</summary>
        public static bool IsFutureExpiry(string yymm, DateTime nowUtc)
        {
            if (yymm is null || yymm.Length != 4 ||
                !int.TryParse(yymm[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int year) ||
                !int.TryParse(yymm[2..], NumberStyles.None, CultureInfo.InvariantCulture, out int month) ||
                month is < 1 or > 12)
            {
                return false;
            }

            var firstDayAfterExpiry = new DateTime(2000 + year, month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
            return nowUtc < firstDayAfterExpiry;
        }

        public static bool IsValidLuhn(string pan)
        {
            if (string.IsNullOrEmpty(pan) || pan.Length is < 12 or > 19 || !pan.All(char.IsAsciiDigit))
            {
                return false;
            }

            int sum = 0;
            bool doubleDigit = false;
            for (int i = pan.Length - 1; i >= 0; i--)
            {
                int digit = pan[i] - '0';
                if (doubleDigit)
                {
                    digit *= 2;
                    if (digit > 9) digit -= 9;
                }

                sum += digit;
                doubleDigit = !doubleDigit;
            }

            return sum % 10 == 0;
        }

        /// <summary>First 6 and last 4, the usual PCI masking.</summary>
        public static string MaskPan(string pan)
        {
            if (string.IsNullOrEmpty(pan)) return "";
            if (pan.Length < 13) return new string('*', pan.Length);
            return $"{pan[..6]}{new string('*', pan.Length - 10)}{pan[^4..]}";
        }

        /// <summary>Masks the PAN part and wipes everything after the separator.</summary>
        public static string MaskTrack2(string track2)
        {
            if (string.IsNullOrEmpty(track2)) return "";
            int separator = track2.IndexOfAny(new[] { '=', 'D' });
            if (separator < 0) return MaskPan(track2);
            return $"{MaskPan(track2[..separator])}={new string('*', track2.Length - separator - 1)}";
        }
    }
}
