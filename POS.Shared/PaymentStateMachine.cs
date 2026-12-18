namespace POS.Shared
{
    public enum TerminalState
    {
        Idle,
        AmountEntered,
        CardRead,
        Processing,
        Approved,
        Declined,
        Cancelled
    }

    /// <summary>
    /// The register's payment flow: Idle -> AmountEntered -> CardRead -> Processing -> Approved/Declined -> Idle.
    /// Cash skips the card step. Every method returns false if you call it from the wrong state,
    /// so the UI can't double-charge by mashing buttons.
    ///
    /// Used to live in the WinForms project with a Forms timer inside it. Moved it here so it can be
    /// unit tested and so the timer stops leaking one instance per sale.
    /// </summary>
    public sealed class PaymentStateMachine
    {
        private int _generation;

        public TerminalState CurrentState { get; private set; } = TerminalState.Idle;
        public decimal Amount { get; private set; }
        public string CardMethod { get; private set; } = "";

        /// <summary>How long the result stays on screen before going back to Idle. Tests set this to zero.</summary>
        public TimeSpan ResetDelay { get; set; } = TimeSpan.FromSeconds(2);

        public event Action<TerminalState, string>? OnStateChanged;

        public bool IsBusy => CurrentState is TerminalState.CardRead or TerminalState.Processing;

        public bool EnterAmount(decimal amount)
        {
            if (CurrentState != TerminalState.Idle || amount <= 0) return false;
            Amount = amount;
            Move(TerminalState.AmountEntered, $"AMOUNT: {Money.Display(Amount)}");
            return true;
        }

        /// <summary>
        /// Takes a totalled sale back to Idle so the basket can be edited. Without this the register
        /// let you remove items after TOTAL and then charged the old total.
        /// </summary>
        public bool ReopenSale()
        {
            if (CurrentState != TerminalState.AmountEntered) return false;
            Amount = 0;
            Move(TerminalState.Idle, "SALE REOPENED");
            return true;
        }

        public bool ReadCard(string method)
        {
            if (CurrentState != TerminalState.AmountEntered) return false;
            CardMethod = method;
            Move(TerminalState.CardRead, $"{method} DETECTED\nPROCESSING...");
            return true;
        }

        public bool Process()
        {
            if (CurrentState != TerminalState.CardRead) return false;
            Move(TerminalState.Processing, "CONTACTING HOST...");
            return true;
        }

        public bool BeginCashPayment()
        {
            if (CurrentState != TerminalState.AmountEntered) return false;
            CardMethod = "CASH";
            Move(TerminalState.Processing, "CASH PAYMENT\nRECORDING SALE...");
            return true;
        }

        public bool CompleteHostResult(bool approved, string reason, string receiptText)
        {
            if (CurrentState != TerminalState.Processing) return false;

            if (approved)
            {
                Move(TerminalState.Approved, string.IsNullOrWhiteSpace(receiptText)
                    ? $"APPROVED\n{Money.Display(Amount)}\nTHANK YOU"
                    : receiptText);
            }
            else
            {
                Move(TerminalState.Declined, string.IsNullOrWhiteSpace(receiptText)
                    ? $"DECLINED\n{reason}"
                    : receiptText);
            }

            ScheduleReset();
            return true;
        }

        /// <summary>Cancel is refused while the host is being contacted. Same as a real pin pad.</summary>
        public bool Cancel()
        {
            if (IsBusy) return false;
            Move(TerminalState.Cancelled, "CANCELLED");
            ScheduleReset();
            return true;
        }

        private void Move(TerminalState state, string message)
        {
            CurrentState = state;
            _generation++;
            OnStateChanged?.Invoke(state, message);
        }

        private async void ScheduleReset()
        {
            int generation = _generation;
            if (ResetDelay > TimeSpan.Zero)
            {
                await Task.Delay(ResetDelay);
            }

            // Something else happened while we waited, so this reset is stale.
            if (generation != _generation) return;

            CurrentState = TerminalState.Idle;
            Amount = 0;
            CardMethod = "";
            _generation++;
            OnStateChanged?.Invoke(TerminalState.Idle, "READY");
        }
    }
}
