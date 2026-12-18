using Omega;

namespace POS.Tests;

public class CardManagerTests
{
    [Theory]
    [InlineData(TestCards.Visa, true)]
    [InlineData(TestCards.Mastercard, true)]
    [InlineData(TestCards.Mastercard2Series, true)]
    [InlineData(TestCards.Amex, true)]
    [InlineData("4111111111111112", false)]
    [InlineData("41111111111", false)]
    [InlineData("4111-1111-1111-1111", false)]
    [InlineData("", false)]
    public void Luhn_check(string pan, bool valid)
    {
        Assert.Equal(valid, CardManager.IsValidLuhn(pan));
    }

    [Theory]
    [InlineData(TestCards.Visa, "VISA")]
    [InlineData(TestCards.Mastercard, "MASTERCARD")]
    [InlineData(TestCards.Mastercard2Series, "MASTERCARD")]
    [InlineData(TestCards.Amex, null)]
    public void Brand_detection(string pan, string? brand)
    {
        Assert.Equal(brand, CardManager.DetectBrand(pan));
    }

    [Theory]
    [InlineData("2612", true)]
    [InlineData("2512", true)]
    [InlineData("2511", false)]
    [InlineData("2513", false)]
    [InlineData("abcd", false)]
    public void Expiry_is_valid_through_the_end_of_the_month(string yymm, bool valid)
    {
        var now = new DateTime(2025, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(valid, CardManager.IsFutureExpiry(yymm, now));
    }

    [Fact]
    public void Masking_keeps_first_six_and_last_four_only()
    {
        Assert.Equal("411111******1111", CardManager.MaskPan(TestCards.Visa));
        string track2 = CardManager.MaskTrack2($"{TestCards.Visa}=29121010000000000000");
        Assert.DoesNotContain("2912", track2);
        Assert.StartsWith("411111", track2);
    }
}
