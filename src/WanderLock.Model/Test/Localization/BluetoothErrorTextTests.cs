namespace WanderLock.Test.Localization;

/// <summary>
/// Why Bluetooth stopped, in words users can read and translators can translate: the Windows
/// <c>BluetoothError</c> code names (or an exception's message) are only shown when there is no sentence for them.
/// </summary>
public class BluetoothErrorTextTests
{
    [Theory]
    [InlineData("RadioNotAvailable", "Bluetooth is off, or this PC has no Bluetooth")]
    [InlineData("DisabledByUser", "Bluetooth access is turned off in Windows Settings")]
    [InlineData("DisabledByPolicy", "Bluetooth is turned off by your organization")]
    [InlineData("NotSupported", "This PC's Bluetooth doesn't support Bluetooth LE")]
    [InlineData("TransportNotSupported", "This PC's Bluetooth doesn't support Bluetooth LE")]
    [InlineData("ResourceInUse", "Bluetooth is busy")]
    public void KnownReasons_AreSentences(string code, string text)
    {
        Assert.Equal(text, TestStrings.English.DescribeBluetoothError(code));
    }

    [Theory]
    [InlineData("OtherError", "Bluetooth unavailable: OtherError")]
    [InlineData("The device is not ready.", "Bluetooth unavailable: The device is not ready.")]
    [InlineData("", "Bluetooth unavailable: ")]
    public void OtherReasons_AreShownAsTheyCame(string error, string text)
    {
        Assert.Equal(text, TestStrings.English.DescribeBluetoothError(error));
    }
}
