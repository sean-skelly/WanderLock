using BLEUnlockWin.Localization;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.Tests;

/// <summary>The app's English text: tests assert on it whatever the Windows display language of the machine.</summary>
internal static class TestStrings
{
    public static readonly IStrings English = new ResourceStrings(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
}

/// <summary>The repository, found above the test output folder, for tests that check files in the source tree.</summary>
internal static class TestPaths
{
    public static string RepositoryRoot { get; } = Find();

    /// <summary>The app project's folder, <c>src/BLEUnlockWin</c>.</summary>
    public static string AppSource => System.IO.Path.Combine(RepositoryRoot, "src", "BLEUnlockWin");

    private static string Find()
    {
        for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "src", "BLEUnlockWin", "BLEUnlockWin.csproj")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Repository not found above " + AppContext.BaseDirectory);
    }
}

// Hand-written test doubles shared by several test classes. They hold state the tests drive or inspect;
// simple stubs and call checks use Moq instead (Mock.Of, Verify, Raise, Invocations).

/// <summary>Real Bluetooth stand-in: tests inject advertisements and failures.</summary>
internal sealed class FakeAdvertisementSource : IAdvertisementSource
{
    public int StartCount;
    public int StopCount;
    public Exception? StartException;

    public event EventHandler<BleAdvertisement>? Received;
    public event EventHandler<string>? Failed;

    public void Start()
    {
        StartCount++;
        if (StartException != null)
            throw StartException;
    }

    public void Stop() => StopCount++;

    public void Advertise(ulong address, int rssi, string? name = null, IReadOnlyList<Guid>? services = null,
        IReadOnlyDictionary<ushort, byte[]>? manufacturerData = null, BleAddressType addressType = BleAddressType.Unspecified) =>
        Received?.Invoke(this, new BleAdvertisement(address, name, rssi, services, manufacturerData, addressType));

    public void Fail(string error) => Failed?.Invoke(this, error);

    public bool HasSubscribers => Received != null || Failed != null;
}

/// <summary>Records the workstation actions in order ("lock", "screensaver", "off", "wake").</summary>
internal sealed class RecordingWorkstation : IWorkstation
{
    public readonly List<string> Actions = new();
    public bool IsLocked => false;
    public void Lock() => Actions.Add("lock");
    public void StartScreensaver() => Actions.Add("screensaver");
    public void TurnOffDisplay() => Actions.Add("off");
    public void WakeDisplay() => Actions.Add("wake");
}

/// <summary>Reversible but not the identity, so a test can see that only protected bytes are stored.</summary>
internal sealed class XorProtector : ISecretProtector
{
    public bool Fail;

    public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0xA5)).ToArray();

    public byte[] Unprotect(byte[] data) => Fail
        ? throw new System.Security.Cryptography.CryptographicException("cannot decrypt")
        : data.Select(b => (byte)(b ^ 0xA5)).ToArray();
}
