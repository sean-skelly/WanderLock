namespace BLEUnlock.Windows.Test;

/// <summary>
/// <see cref="WinRtDeviceNameReader"/> needs a real phone to read a name (checked by hand with the name probe,
/// PLAN §2); here only that it never throws: a cancelled or impossible read is just "no name".
/// </summary>
public class WinRtDeviceNameReaderTests
{
    [Fact]
    public async Task ACancelledRead_GivesNoName()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Null(await new WinRtDeviceNameReader(NoLog.Instance).ReadNameAsync(BleSender.FromAddress(0x5A1122334401, BleAddressType.Random), includeModel: true, cancelled.Token));
    }
}
