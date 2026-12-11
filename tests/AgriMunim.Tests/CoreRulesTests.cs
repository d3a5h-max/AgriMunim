using AgriMunim.Core.Business;
using AgriMunim.Core.Money;
using AgriMunim.Core.Security;
using Xunit;

namespace AgriMunim.Tests;

public class FinancialYearTests
{
    [Theory]
    [InlineData(2026, 4, 1, 2026)]
    [InlineData(2026, 12, 31, 2026)]
    [InlineData(2027, 3, 31, 2026)]
    [InlineData(2026, 3, 31, 2025)]
    [InlineData(2025, 1, 15, 2024)]
    public void Financial_year_starts_on_first_april(int year, int month, int day, int expectedStart)
    {
        var fy = FinancialYear.Containing(new DateOnly(year, month, day));
        Assert.Equal(expectedStart, fy.StartYear);
    }

    [Fact]
    public void Label_written_on_invoices_uses_the_short_second_year()
    {
        Assert.Equal("2026-27", new FinancialYear(2026).Label);
        Assert.Equal("1999-00", new FinancialYear(1999).Label);
    }

    [Fact]
    public void Boundaries_are_inclusive()
    {
        var fy = new FinancialYear(2026);
        Assert.Equal(new DateOnly(2026, 4, 1), fy.Start);
        Assert.Equal(new DateOnly(2027, 3, 31), fy.End);
        Assert.True(fy.Contains(new DateOnly(2026, 4, 1)));
        Assert.True(fy.Contains(new DateOnly(2027, 3, 31)));
        Assert.False(fy.Contains(new DateOnly(2027, 4, 1)));
    }
}

public class AmountTests
{
    [Theory]
    [InlineData(12.345, 1235)]
    [InlineData(0, 0)]
    [InlineData(1990.99, 199099)]
    public void Rupees_convert_to_paise_without_value_loss(double rupees, long expectedPaise)
    {
        Assert.Equal(expectedPaise, Amount.ToPaise((decimal)rupees));
    }

    [Fact]
    public void Paise_round_trip_through_rupees()
    {
        for (long paise = 0; paise < 1000; paise += 7)
        {
            Assert.Equal(paise, Amount.ToPaise(Amount.FromPaise(paise)));
        }
    }

    [Theory]
    [InlineData(12345, 12300)]
    [InlineData(12449, 12400)]
    [InlineData(12450, 12500)]
    public void Grand_total_rounds_to_the_nearest_rupee_half_up(long paise, long expected)
    {
        Assert.Equal(expected, Amount.RoundToRupee(paise));
    }

    [Fact]
    public void Formatting_uses_indian_digit_grouping()
    {
        Assert.Equal("1,23,456.50", Amount.Format(12_345_650));
        Assert.Equal("0.00", Amount.Format(0));
    }
}

public class PinHasherTests
{
    [Fact]
    public void Correct_pin_verifies_and_wrong_pin_does_not()
    {
        var stored = PinHasher.Hash("4821");

        Assert.True(PinHasher.Verify("4821", stored));
        Assert.False(PinHasher.Verify("4822", stored));
    }

    [Fact]
    public void Same_pin_hashes_differently_each_time()
    {
        Assert.NotEqual(PinHasher.Hash("4821"), PinHasher.Hash("4821"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("4821")]
    [InlineData("pbkdf2-sha256.notanumber.AAAA.AAAA")]
    [InlineData("md5.1000.AAAA.AAAA")]
    [InlineData("pbkdf2-sha256.1000.!!!.AAAA")]
    public void Damaged_or_foreign_hashes_are_rejected(string? stored)
    {
        Assert.False(PinHasher.Verify("4821", stored));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("1234567")]
    [InlineData("12a4")]
    [InlineData("")]
    public void Pin_must_be_four_to_six_digits(string pin)
    {
        Assert.False(PinHasher.IsAcceptablePin(pin));
        Assert.Throws<ArgumentException>(() => PinHasher.Hash(pin));
    }

    [Fact]
    public void Six_digit_pin_is_accepted()
    {
        Assert.True(PinHasher.IsAcceptablePin("123456"));
        Assert.True(PinHasher.Verify("123456", PinHasher.Hash("123456")));
    }
}
