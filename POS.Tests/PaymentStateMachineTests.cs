using POS.Shared;

namespace POS.Tests;

public class PaymentStateMachineTests
{
    private static PaymentStateMachine NewMachine() => new() { ResetDelay = TimeSpan.Zero };

    [Fact]
    public void Card_happy_path()
    {
        var machine = NewMachine();
        var states = new List<TerminalState>();
        machine.OnStateChanged += (state, _) => states.Add(state);

        Assert.True(machine.EnterAmount(4.98m));
        Assert.True(machine.ReadCard("TAP"));
        Assert.True(machine.Process());
        Assert.True(machine.CompleteHostResult(true, "Approved", ""));

        Assert.Equal(
            new[] { TerminalState.AmountEntered, TerminalState.CardRead, TerminalState.Processing, TerminalState.Approved, TerminalState.Idle },
            states);
        Assert.Equal(0m, machine.Amount);
    }

    [Fact]
    public void Wrong_order_is_refused()
    {
        var machine = NewMachine();

        Assert.False(machine.ReadCard("TAP"));
        Assert.False(machine.Process());
        Assert.False(machine.CompleteHostResult(true, "", ""));
        Assert.False(machine.EnterAmount(0m));
        Assert.False(machine.EnterAmount(-5m));
        Assert.Equal(TerminalState.Idle, machine.CurrentState);
    }

    [Fact]
    public void Mashing_pay_twice_only_charges_once()
    {
        var machine = NewMachine();
        machine.EnterAmount(10m);

        Assert.True(machine.ReadCard("TAP"));
        Assert.False(machine.ReadCard("TAP"));
        Assert.True(machine.Process());
        Assert.False(machine.BeginCashPayment());
    }

    [Fact]
    public void Cancel_is_refused_while_talking_to_the_host()
    {
        var machine = NewMachine();
        machine.EnterAmount(10m);
        machine.ReadCard("INSERT");
        machine.Process();

        Assert.True(machine.IsBusy);
        Assert.False(machine.Cancel());
        Assert.Equal(TerminalState.Processing, machine.CurrentState);
    }

    [Fact]
    public void Reopen_takes_a_totalled_sale_back_to_idle()
    {
        var machine = NewMachine();
        machine.EnterAmount(10m);

        Assert.True(machine.ReopenSale());
        Assert.Equal(TerminalState.Idle, machine.CurrentState);
        Assert.Equal(0m, machine.Amount);
        Assert.False(machine.ReopenSale());
    }

    [Fact]
    public async Task A_stale_reset_does_not_wipe_a_new_sale()
    {
        // Old version: a Forms timer from the previous sale could fire in the middle of the next one.
        var machine = new PaymentStateMachine { ResetDelay = TimeSpan.FromMilliseconds(150) };
        machine.EnterAmount(5m);
        machine.Cancel();

        await Task.Delay(400);
        Assert.Equal(TerminalState.Idle, machine.CurrentState);

        machine.EnterAmount(7m);
        machine.ReadCard("TAP");
        machine.Process();
        machine.CompleteHostResult(false, "Do not honor", "");
        machine.ResetDelay = TimeSpan.FromSeconds(5);

        Assert.Equal(TerminalState.Declined, machine.CurrentState);
    }
}
