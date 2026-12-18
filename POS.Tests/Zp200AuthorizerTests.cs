using POS.Shared;
using ZP200;

namespace POS.Tests;

public class Zp200AuthorizerTests
{
    private static Dictionary<string, string> Sale(string amount, string stan = "000001", string terminal = "TERM-001", string batch = "B001", string mti = "0200") => new(StringComparer.OrdinalIgnoreCase)
    {
        ["sg.MTI"] = mti,
        ["am.AMOUNT"] = amount,
        ["ng.STAN"] = stan,
        ["ng.TRSNUM"] = "1000001",
        ["sg.TERMINALID"] = terminal,
        ["sg.BATCHID"] = batch,
        ["dg.TRSDATE"] = "20261218"
    };

    private static Zp200Authorizer AlwaysApprove() => new(approvalRate: 100, declineAbove: 5000m, nextRandom: _ => 0);

    [Fact]
    public void Approves_a_normal_sale()
    {
        var response = AlwaysApprove().Handle(Sale("4.98"));

        Assert.Equal("00", response["cg.HOSTRESPCODE"]);
        Assert.Equal("true", response["bg.APPROVEDFLAG"]);
        Assert.Equal("0210", response["sg.MTI"]);
        Assert.Equal(6, response["sg.HOSTAUTHCODE"].Length);
    }

    [Theory]
    [InlineData("0.00", "13")]
    [InlineData("-1.00", "13")]
    [InlineData("5000.01", "61")]
    public void Declines_bad_amounts(string amount, string code)
    {
        Assert.Equal(code, AlwaysApprove().Handle(Sale(amount))["cg.HOSTRESPCODE"]);
    }

    [Fact]
    public void Zero_percent_approval_declines_with_05()
    {
        var host = new Zp200Authorizer(approvalRate: 0, nextRandom: _ => 0);
        Assert.Equal("05", host.Handle(Sale("1.00"))["cg.HOSTRESPCODE"]);
    }

    [Fact]
    public void Same_stan_twice_is_a_duplicate()
    {
        var host = AlwaysApprove();
        Assert.Equal("00", host.Handle(Sale("1.00", stan: "000042"))["cg.HOSTRESPCODE"]);
        Assert.Equal("94", host.Handle(Sale("1.00", stan: "000042"))["cg.HOSTRESPCODE"]);

        // Same STAN on another terminal is fine.
        Assert.Equal("00", host.Handle(Sale("1.00", stan: "000042", terminal: "TERM-002"))["cg.HOSTRESPCODE"]);
    }

    [Fact]
    public void Advice_is_booked_once_even_if_resent()
    {
        var host = AlwaysApprove();
        Assert.Equal("00", host.Handle(Sale("3.00", stan: "000007", mti: "0220"))["cg.HOSTRESPCODE"]);
        Assert.Equal("94", host.Handle(Sale("3.00", stan: "000007", mti: "0220"))["cg.HOSTRESPCODE"]);

        var settle = host.Handle(Settlement(count: 1, total: "3.00"));
        Assert.Equal("00", settle["cg.HOSTRESPCODE"]);
    }

    [Fact]
    public void Batch_close_balances_when_totals_match()
    {
        var host = AlwaysApprove();
        host.Handle(Sale("1.49", stan: "000001"));
        host.Handle(Sale("2.19", stan: "000002"));
        host.Handle(Sale("9999.00", stan: "000003")); // declined, not counted

        var response = host.Handle(Settlement(count: 2, total: "3.68"));

        Assert.Equal("00", response["cg.HOSTRESPCODE"]);
        Assert.Equal("2", response["ng.HOSTCARDCOUNT"]);
        Assert.Equal("3.68", response["am.HOSTCARDTOTAL"]);
    }

    [Fact]
    public void Batch_close_out_of_balance_returns_95()
    {
        var host = AlwaysApprove();
        host.Handle(Sale("1.49", stan: "000001"));

        var response = host.Handle(Settlement(count: 1, total: "149.00"));

        Assert.Equal("95", response["cg.HOSTRESPCODE"]);
        Assert.Equal("1.49", response["am.HOSTCARDTOTAL"]);
    }

    [Fact]
    public void Bind_address_accepts_localhost()
    {
        Assert.Equal(System.Net.IPAddress.Loopback, Zp200Server.ResolveBindAddress("localhost"));
        Assert.Equal(System.Net.IPAddress.Any, Zp200Server.ResolveBindAddress("any"));
        Assert.Throws<ArgumentException>(() => Zp200Server.ResolveBindAddress("not-an-ip"));
    }

    private static Dictionary<string, string> Settlement(int count, string total) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["sg.MTI"] = "0500",
        ["sg.TERMINALID"] = "TERM-001",
        ["sg.BATCHID"] = "B001",
        ["ng.CARDCOUNT"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["am.CARDTOTAL"] = total
    };
}
