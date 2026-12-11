using AgriMunim.Core.Gst;
using Xunit;

namespace AgriMunim.Tests;

public class GstinTests
{
    [Theory]
    [InlineData("27AAPFU0939F1ZV")]
    public void Known_valid_gstins_pass(string gstin)
    {
        Assert.Equal(GstinCheck.Valid, Gstin.Validate(gstin));
    }

    [Theory]
    [InlineData("29AABCU9603R1Z")]
    [InlineData("07AAACR4849R1Z")]
    [InlineData("27AAPFU0939F1Z")]
    public void Any_prefix_with_its_check_digit_is_valid(string prefix)
    {
        Assert.Equal(GstinCheck.Valid, Gstin.Validate(prefix + Gstin.CheckDigit(prefix)));
    }

    [Fact]
    public void Check_digit_is_computed_from_the_first_fourteen_characters()
    {
        const string gstin = "27AAPFU0939F1ZV";
        Assert.Equal(gstin[14], Gstin.CheckDigit(gstin[..14]));
    }

    [Fact]
    public void Wrong_check_digit_is_reported_separately_from_a_bad_shape()
    {
        Assert.Equal(GstinCheck.WrongChecksum, Gstin.Validate("27AAPFU0939F1ZX"));
        Assert.Equal(GstinCheck.WrongFormat, Gstin.Validate("27AAPFU0939F1AX"));
        Assert.Equal(GstinCheck.WrongFormat, Gstin.Validate("27AAPFU0939F1Z-"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("27AAPFU0939F1Z")]
    [InlineData("27AAPFU0939F1ZVX")]
    public void Wrong_length_is_rejected(string? gstin)
    {
        Assert.Equal(GstinCheck.WrongLength, Gstin.Validate(gstin));
    }

    [Fact]
    public void Lowercase_and_padding_are_accepted()
    {
        Assert.Equal(GstinCheck.Valid, Gstin.Validate("  27aapfu0939f1zv "));
    }

    [Fact]
    public void State_code_comes_from_the_first_two_digits()
    {
        Assert.Equal(27, Gstin.StateCodeOf("27AAPFU0939F1ZV"));
    }
}
