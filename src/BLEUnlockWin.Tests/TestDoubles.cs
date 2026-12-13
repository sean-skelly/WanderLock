using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.Tests;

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
