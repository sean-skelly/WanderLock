namespace WanderLock.Test.Bluetooth;

/// <summary>The model number a device gives (Device Information service), as shown to the user.</summary>
public class AppleModelNamesTests
{
    [Theory]
    [InlineData("iPhone14,5", "iPhone 13")]           // from the macOS table
    [InlineData("Watch6,9", "Apple Watch Series 7")]
    [InlineData("AppleTV11,1", "Apple TV 4K (2nd generation)")]
    [InlineData("iPhone17,1", "iPhone 16 Pro")]       // added since
    [InlineData("iPhone17,5", "iPhone 16e")]
    [InlineData("iPhone18,4", "iPhone Air")]
    [InlineData("iPhone19,2", "iPhone 18 Pro")]
    [InlineData("iPhone19,3", "iPhone 18 Pro Max")]   // one number for the US, one for elsewhere
    [InlineData("iPhone19,7", "iPhone 18 Pro Max")]
    [InlineData("iPad13,18", "iPad (10th generation)")]
    [InlineData("iPad14,5", "iPad Pro 12.9-inch (6th generation)")]
    [InlineData("iPad15,7", "iPad (A16)")]
    [InlineData("iPad16,1", "iPad mini (A17 Pro)")]   // Wi-Fi
    [InlineData("iPad16,2", "iPad mini (A17 Pro)")]   // Wi-Fi + Cellular
    [InlineData("iPad16,6", "iPad Pro 13-inch (M4)")]
    [InlineData("iPad16,8", "iPad Air 11-inch (M4)")]
    [InlineData("iPad17,1", "iPad Pro 11-inch (M5)")]
    [InlineData("Watch6,18", "Apple Watch Ultra")]
    [InlineData("Watch7,16", "Apple Watch SE 3")]
    [InlineData("Watch8,2", "Apple Watch Series 12")]
    [InlineData("AppleTV14,1", "Apple TV 4K (3rd generation)")]
    [InlineData("AudioAccessory6,1", "HomePod (2nd generation)")]
    [InlineData(" iPhone15,2 ", "iPhone 14 Pro")]
    [InlineData("Mac16,11", "Mac mini (M4 Pro, 2024)")]       // Macs, from Apple's support pages
    [InlineData("Mac16,10", "Mac mini (M4, 2024)")]
    [InlineData("Mac15,14", "Mac Studio (M3 Ultra, 2025)")]
    [InlineData("Mac17,5", "MacBook Neo")]                    // not on those pages (in December 2026)
    [InlineData("Mac18,2", "iMac (24-inch, M6)")]             // those pages give this iMac other numbers
    [InlineData("iMac14,3", "iMac (21.5-inch, Late 2013)")]
    [InlineData("iMac13,3", "iMac (21.5-inch, Early 2013)")]
    [InlineData("MacPro5,1", "Mac Pro (Mid 2010 or Mid 2012)")] // one number for both years
    [InlineData("Mac16,8", "MacBook Pro (14-inch, M4 Pro or M4 Max, 2024)")] // the source doesn't say which
    [InlineData("MacBookPro18,1", "MacBook Pro (16-inch, 2021)")]            // the source names no chip
    [InlineData("iMac21,1", "iMac (24-inch, M1, 2021)")]
    [InlineData("MacBookPro15,1", "MacBook Pro (15-inch, 2018 or 2019)")] // one number for both years
    public void KnownIdentifiers_GiveTheirMarketingName(string model, string name)
    {
        Assert.Equal(name, AppleModelNames.Describe(model));
    }

    [Theory]
    [InlineData("iPhone99,3", "iPhone")]              // newer than the table
    [InlineData("iPad99,6", "iPad")]
    [InlineData("Watch99,1", "Apple Watch")]
    [InlineData("MacBookPro99,1", "Mac")]
    [InlineData("Mac99,1", "Mac")]
    [InlineData("iMac99,1", "Mac")]
    [InlineData("AudioAccessory99,1", "HomePod")]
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
    [InlineData("iPad", "iPad16,1", "iPad mini (A17 Pro)")]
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
