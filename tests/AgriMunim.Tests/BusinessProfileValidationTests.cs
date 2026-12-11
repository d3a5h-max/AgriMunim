using AgriMunim.Core.Domain;
using Xunit;

namespace AgriMunim.Tests;

public sealed class BusinessProfileValidationTests
{
    private static BusinessProfile Valid() => new()
    {
        ShopName = "Shree Agro Agency",
        OwnerName = "Ramesh Patil",
        MobileNumber = "9876543210",
        PinCode = "413102",
        InvoicePrefix = "INV"
    };

    [Fact]
    public void A_complete_profile_has_no_problems()
        => Assert.Empty(Valid().Validate());

    [Fact]
    public void Missing_shop_name_is_reported()
    {
        var profile = Valid();
        profile.ShopName = " ";

        Assert.Contains("Shop name is required.", profile.Validate());
    }

    [Fact]
    public void Short_mobile_number_is_reported()
    {
        var profile = Valid();
        profile.MobileNumber = "98765";

        Assert.Contains("Mobile number must be 10 digits.", profile.Validate());
    }

    [Fact]
    public void Wrong_length_pin_code_is_reported()
    {
        var profile = Valid();
        profile.PinCode = "4131";

        Assert.Contains("PIN code must be 6 digits.", profile.Validate());
    }

    [Fact]
    public void Bad_gstin_is_reported()
    {
        var profile = Valid();
        profile.Gstin = "27AAPFU0939F1Z5";

        Assert.Contains("The GSTIN is not valid.", profile.Validate());
    }
}
