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
    [InlineData("Mac16,11", "Mac mini (M4 Pro, 2024)")]       // Macs, from Apple's support pages
    [InlineData("Mac16,10", "Mac mini (M4, 2024)")]
    [InlineData("Mac15,14", "Mac Studio (M3 Ultra, 2025)")]
    [InlineData("Mac16,8", "MacBook Pro (14-inch, M4 Pro or M4 Max, 2024)")] // the source doesn't say which
    [InlineData("MacBookPro18,1", "MacBook Pro (16-inch, 2021)")]            // the source names no chip
    [InlineData("iMac21,1", "iMac (24-inch, M1, 2021)")]
    [InlineData("MacBookPro15,1", "MacBook Pro (15-inch, 2018 or 2019)")] // one number for both years
    public void KnownIdentifiers_GiveTheirMarketingName(string model, string name)
    {
        Assert.Equal(name, AppleModelNames.Describe(model));
    }

    [Theory]
    [InlineData("iPhone19,3", "iPhone")]              // the user's phone (2026): newer than the table
    [InlineData("iPad16,6", "iPad")]
    [InlineData("Watch9,1", "Apple Watch")]
    [InlineData("MacBookPro99,1", "Mac")]
    [InlineData("Mac99,1", "Mac")]
    [InlineData("iMac99,1", "Mac")]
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

    [Theory]
    [InlineData("MyPhone", "iPhone14,5", "MyPhone (iPhone 13)")]
    [InlineData("iPhone", "iPhone14,5", "iPhone 13")]
    [InlineData("Mac", "Mac16,11", "Mac mini (M4 Pro, 2024)")]
    [InlineData("Mac", "MacBookPro18,1", "MacBook Pro (16-inch, 2021)")]
    [InlineData("Mac mini (M4 Pro, 2024)", "Mac16,11", "Mac mini (M4 Pro, 2024)")] // named after its model
    [InlineData("Mac", "Mac99,1", "Mac (Mac99,1)")]                // newer than the table
    [InlineData("iPhone", "iPhone99,1", "iPhone (iPhone99,1)")]
    [InlineData("MyPhone", "iPhone99,1", "MyPhone (iPhone)")]
    [InlineData("MyPhone", "", "MyPhone")]
    public void NameWithModel_SaysEachThingOnce(string name, string model, string expected)
    {
        Assert.Equal(expected, AppleModelNames.NameWithModel(name, model));
    }
}
