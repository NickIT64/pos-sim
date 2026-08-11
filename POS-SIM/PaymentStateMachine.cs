using System;

namespace POS_SIM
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

    public class PaymentStateMachine
    {
        public TerminalState CurrentState { get; private set; } = TerminalState.Idle;
        public decimal Amount { get; private set; } = 0;
        public string CardMethod { get; private set; } = "";

        public event Action<TerminalState, string>? OnStateChanged;

        public void EnterAmount(decimal amount)
        {
            if (CurrentState != TerminalState.Idle) return;
            Amount = amount;
            CurrentState = TerminalState.AmountEntered;
            OnStateChanged?.Invoke(CurrentState, $"AMOUNT: {Amount:C}");
        }

        public void ReadCard(string method)
        {
            if (CurrentState != TerminalState.AmountEntered) return;
            CardMethod = method;
            CurrentState = TerminalState.CardRead;
            OnStateChanged?.Invoke(CurrentState, $"{method} DETECTED\nPROCESSING...");
        }

        public bool Process()
        {
            if (CurrentState != TerminalState.CardRead) return false;
            CurrentState = TerminalState.Processing;
            OnStateChanged?.Invoke(CurrentState, "CONTACTING HOST...");
            return true;
        }

        public bool BeginCashPayment()
        {
            if (CurrentState != TerminalState.AmountEntered) return false;
            CardMethod = "CASH";
            CurrentState = TerminalState.Processing;
            OnStateChanged?.Invoke(CurrentState, "CASH PAYMENT\nRECORDING SALE...");
            return true;
        }

        public void CompleteHostResult(bool approved, string reason, string receiptText)
        {
            if (CurrentState != TerminalState.Processing) return;

            if (approved)
                Approve(receiptText);
            else
                Decline(reason, receiptText);
        }

        private void Approve(string receiptText)
        {
            CurrentState = TerminalState.Approved;
            OnStateChanged?.Invoke(CurrentState, string.IsNullOrWhiteSpace(receiptText)
                ? $"APPROVED\n{Amount:C}\nTHANK YOU!"
                : receiptText);
            Reset();
        }

        private void Decline(string reason, string receiptText)
        {
            CurrentState = TerminalState.Declined;
            OnStateChanged?.Invoke(CurrentState, string.IsNullOrWhiteSpace(receiptText)
                ? $"DECLINED\n{reason}"
                : receiptText);
            Reset();
        }

        public void Cancel()
        {
            CurrentState = TerminalState.Cancelled;
            OnStateChanged?.Invoke(CurrentState, "CANCELLED");
            Reset();
        }

        private void Reset()
        {
            var timer = new System.Windows.Forms.Timer();
            timer.Interval = 2000;
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                CurrentState = TerminalState.Idle;
                Amount = 0;
                CardMethod = "";
                OnStateChanged?.Invoke(CurrentState, "READY");
            };
            timer.Start();
        }
    }
}
