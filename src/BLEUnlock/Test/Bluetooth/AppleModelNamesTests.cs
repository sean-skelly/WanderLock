namespace BLEUnlock.Test.Bluetooth;

/// <summary>The model number a device gives (Device Information service), as shown to the user.</summary>
public class AppleModelNamesTests
{
    [Theory]
    [InlineData("iPhone14,5", "iPhone 13")]           // from the macOS table
    [InlineData("Watch6,9", "Apple Watch Series 7")]
    [InlineData("AppleTV11,1", "Apple TV 4K (2nd generation)")]
    [InlineData("iPhone17,1", "iPhone 16 Pro")]       // added since
    [InlineData("iPhone17,5", "iPhone 16e")]
    [InlineData(" iPhone15,2 ", "iPhone 14 Pro")]
    public void KnownIdentifiers_GiveTheirMarketingName(string model, string name)
    {
        Assert.Equal(name, AppleModelNames.Describe(model));
    }

    [Theory]
    [InlineData("iPhone19,3", "iPhone")]              // the user's phone (2026): newer than the table
    [InlineData("iPad16,6", "iPad")]
    [InlineData("Watch9,1", "Apple Watch")]
    [InlineData("MacBookPro18,1", "Mac")]
    [InlineData("Mac16,10", "Mac")]
    [InlineData("iMac21,1", "Mac")]
    [InlineData("AudioAccessory6,1", "HomePod")]
    public void UnknownAppleIdentifiers_GiveTheirFamily(string model, string family)
    {
        Assert.Equal(family, AppleModelNames.Describe(model));
    }

    [Theory]
    [InlineData("SM-S921B")]       // a Samsung model number
    [InlineData("Pixel 9")]
    [InlineData("iPhone")]         // no major,minor: not an identifier
    public void OtherModelNumbers_AreShownAsTheyAre(string model)
    {
        Assert.Equal(model, AppleModelNames.Describe(model));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void NoModel_IsEmpty(string model)
    {
        Assert.Equal("", AppleModelNames.Describe(model));
    }
}
