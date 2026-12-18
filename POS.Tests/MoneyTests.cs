using POS.Shared;

namespace POS.Tests;

public class MoneyTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("sr-Latn-BA")]
    [InlineData("de-DE")]
    public void Wire_format_is_the_same_on_every_pc(string culture)
    {
        using var cultureScope = new CultureScope(culture);

        Assert.Equal("1.49", Money.ToWire(1.49m));
        Assert.Equal("1234.50", Money.ToWire(1234.5m));
        Assert.True(Money.TryParseWire("1.49", out decimal parsed));
        Assert.Equal(1.49m, parsed);
    }

    [Fact]
    public void The_old_bug_one_forty_nine_does_not_become_149()
    {
        // The old code wrote amounts with the PC's culture. On a Bosnian PC that's "1,49",
        // and the host parsed it with the invariant culture where comma is a thousands separator: 149.00.
        using var cultureScope = new CultureScope("sr-Latn-BA");

        string wire = Money.ToWire(1.49m);
        Assert.Equal(1.49m, Money.ParseWireOrZero(wire));
        Assert.False(Money.TryParseWire("1,49", out _));
    }

    [Theory]
    [InlineData("20", 20.00)]
    [InlineData("20.00", 20.00)]
    [InlineData("20,00", 20.00)]
    [InlineData("1.234,50", 1234.50)]
    [InlineData("1,234.50", 1234.50)]
    [InlineData(" 7.5 ", 7.50)]
    public void Cashier_input_accepts_dot_or_comma(string input, double expected)
    {
        using var cultureScope = new CultureScope("sr-Latn-BA");

        Assert.True(Money.TryParseUserInput(input, out decimal amount));
        Assert.Equal((decimal)expected, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Cashier_input_rejects_junk(string? input)
    {
        Assert.False(Money.TryParseUserInput(input, out _));
    }

    [Fact]
    public void Display_does_not_depend_on_culture()
    {
        using var cultureScope = new CultureScope("sr-Latn-BA");
        Assert.Equal("$1,234.50", Money.Display(1234.5m));
    }
}
