namespace Omega
{
    public sealed class CardManager
    {
        private readonly OmegaLogger _logger;

        public CardManager(OmegaLogger logger)
        {
            _logger = logger;
        }

        public bool ValidateCard(ProxyTransactionContext context, out string reason)
        {
            var card = context.Request.Card;

            _logger.AddNvp("CardManager", context, "sm.PAN", card.Pan, MaskPan(card.Pan));
            _logger.AddNvp("CardManager", context, "dm.EXPDATE", card.ExpDate);
            _logger.AddNvp("CardManager", context, "so.CARDHOLDERNAME", card.CardholderName);
            _logger.AddNvp("CardManager", context, "cm.CARDBRAND", card.CardBrand);
            _logger.AddNvp("CardManager", context, "bm.CARDPRESENT", "true");
            _logger.AddNvp("CardManager", context, "sm.TRACK2", card.Track2);
            _logger.AddNvp("CardManager", context, "co.POSENTRYMODE", context.Request.PosEntryMode);

            if (!IsSupportedBin(card.Pan))
            {
                reason = "Unsupported BIN range";
                LogValidationResult(context, false, reason);
                return false;
            }

            if (!IsValidLuhn(card.Pan))
            {
                reason = "Invalid PAN format";
                LogValidationResult(context, false, reason);
                return false;
            }

            if (!IsFutureExpiry(card.ExpDate))
            {
                reason = "Expired card";
                LogValidationResult(context, false, reason);
                return false;
            }

            reason = "Card validated";
            LogValidationResult(context, true, reason);
            return true;
        }

        private void LogValidationResult(ProxyTransactionContext context, bool valid, string reason)
        {
            _logger.AddNvp("CardManager", context, "bg.CARDVALID", valid.ToString().ToLowerInvariant());
            _logger.AddNvp("CardManager", context, "sg.RESPONSEREASON", reason);
        }

        private static bool IsSupportedBin(string pan)
        {
            return pan.StartsWith('4') || pan.StartsWith("51") || pan.StartsWith("52") ||
                   pan.StartsWith("53") || pan.StartsWith("54") || pan.StartsWith("55");
        }

        private static bool IsFutureExpiry(string yymm)
        {
            if (yymm.Length != 4 ||
                !int.TryParse(yymm[..2], out int year) ||
                !int.TryParse(yymm[2..], out int month) ||
                month is < 1 or > 12)
            {
                return false;
            }

            var expiry = new DateTime(2000 + year, month, 1).AddMonths(1).AddTicks(-1);
            return expiry >= DateTime.UtcNow;
        }

        private static bool IsValidLuhn(string pan)
        {
            if (pan.Length < 12 || pan.Any(ch => !char.IsDigit(ch)))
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
                    if (digit > 9)
                    {
                        digit -= 9;
                    }
                }

                sum += digit;
                doubleDigit = !doubleDigit;
            }

            return sum % 10 == 0;
        }

        private static string MaskPan(string pan)
        {
            if (pan.Length <= 10)
            {
                return pan;
            }

            return $"{pan[..6]}******{pan[^4..]}";
        }
    }
}
