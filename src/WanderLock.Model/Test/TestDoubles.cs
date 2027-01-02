namespace WanderLock.Test;

// Hand-written test doubles shared by several test classes. They hold state the tests drive or inspect;
// simple stubs and call checks use Moq instead (Mock.Of, Verify, Raise, Invocations).

/// <summary>Real Bluetooth stand-in: tests inject advertisements and failures.</summary>
internal sealed class FakeAdvertisementSource : IAdvertisementSource
{
    public int StartCount;
    public int StopCount;
    public Exception? StartException { get; set; }

    private readonly SingleListener<(Action<BleAdvertisement> Received, Action<string> Failed)> _listener = new();

    public IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed) =>
        _listener.Listen((received, failed));

    public void Start()
    {
        StartCount++;
        Maker = null;
        if (StartException is not null)
            throw StartException;
    }

    public void Stop() => StopCount++;

    /// <summary>The maker it was last asked to listen to, or null for everything.</summary>
    public ushort? Maker { get; private set; }

    /// <summary>False: it can't change what it listens to, as when Bluetooth is busy.</summary>
    public bool CanChangeMaker { get; set; } = true;

    public int MakerRequests;

    public bool ListenOnlyTo(ushort? companyId)
    {
        MakerRequests++;
        if (CanChangeMaker)
            Maker = companyId;
        return CanChangeMaker;
    }

    public void Advertise(ulong address, int rssi, string name = "", IReadOnlyList<Guid>? services = null,
        IReadOnlyDictionary<ushort, byte[]>? manufacturerData = null, BleAddressType addressType = BleAddressType.Unspecified,
        bool isConnectable = true) =>
        Advertise(BleSender.FromAddress(address, addressType), rssi, name, services, manufacturerData, isConnectable);

    public void Advertise(BleSender sender, int rssi, string name = "", IReadOnlyList<Guid>? services = null,
        IReadOnlyDictionary<ushort, byte[]>? manufacturerData = null, bool isConnectable = true) =>
        _listener.Current.Received?.Invoke(new BleAdvertisement(sender, name, rssi, services, manufacturerData, isConnectable));

    public void Fail(string error) => _listener.Current.Failed?.Invoke(error);

    public bool HasListener => _listener.Current.Received is not null;
}

/// <summary>Records the workstation actions in order ("lock", "off", "wake").</summary>
internal sealed class RecordingWorkstation : IWorkstation
{
    public readonly List<string> Actions = [];
    public bool LockWorks { get; set; } = true;
    public bool IsLocked => false;
    public bool Lock() { Actions.Add("lock"); return LockWorks; }
    public void TurnOffDisplay() => Actions.Add("off");
    public void WakeDisplay() => Actions.Add("wake");
}

/// <summary>Saved settings without a file. Use the same one again to see what a restart would load.</summary>
internal sealed class InMemorySettingsStore : ISettingsStore
{
    /// <summary>What is saved; null if nothing is.</summary>
    public string? Json { get; set; }

    /// <summary>What <see cref="MakeBackup"/> backed up because it couldn't be read; null if it was not asked to.</summary>
    public string? Backup { get; private set; }

    /// <summary>What it backed up because an earlier version had saved it; null if it was not asked to.</summary>
    public string? Previous { get; private set; }

    /// <summary>Thrown when the settings are read, like a file that another program holds.</summary>
    public Exception? ReadError { get; set; }

    /// <summary>Thrown when the settings are saved, like a full disk.</summary>
    public Exception? WriteError { get; set; }

    public string? Read() => ReadError is null ? Json : throw ReadError;

    /// <summary>Fails like <see cref="Read"/>, as a file that can't be read can't be backed up.</summary>
    public void MakeBackup(SettingsBackup kind)
    {
        if (kind == SettingsBackup.EarlierVersion)
            Previous = Read();
        else
            Backup = Read();
    }

    public void Write(string json) => Json = WriteError is null ? json : throw WriteError;
}

/// <summary>An automation engine for tests that need one but don't look at it: no devices, dry run.</summary>
internal static class TestEngine
{
    public static ProximityAutomationEngine Create(Settings settings) =>
        new(new ProximityMonitor(() => TimeSpan.Zero, settings), Mock.Of<IIdleTimeSource>(), new DryRunWorkstation(), settings,
            AutomationReactions.None);
}

/// <summary>A signal log for tests that need one but don't look at it.</summary>
internal static class TestSignalLog
{
    public static SignalLog For(ProximityMonitor monitor) => new(NoLog.Instance, monitor, new DeviceNumbers(), () => 0);
}

/// <summary>Reads device names over a connection; each test completes the reads by hand.</summary>
internal sealed class FakeNameReader : IDeviceNameReader
{
    private readonly Dictionary<ulong, TaskCompletionSource<DeviceNameRead?>> _pending = [];

    public List<ulong> Calls { get; } = [];

    /// <summary>Whether each call asked for the model too.</summary>
    public List<bool> ModelRequested { get; } = [];

    /// <summary>The address type each call gave.</summary>
    public List<BleAddressType> Types { get; } = [];

    public Task<DeviceNameRead?> ReadNameAsync(BleSender device, bool includeModel, CancellationToken token)
    {
        var address = DeviceIdentity.ParseAddress(device.Address);
        Types.Add(device.AddressType);
        Calls.Add(address);
        ModelRequested.Add(includeModel);
        var read = new TaskCompletionSource<DeviceNameRead?>();
        _pending[address] = read;
        return read.Task;
    }

    public void Complete(ulong address, string? name, string model = "") =>
        Take(address).SetResult(name is null ? null : new DeviceNameRead(name, model));

    public void Fail(ulong address, Exception error) => Take(address).SetException(error);

    private TaskCompletionSource<DeviceNameRead?> Take(ulong address)
    {
        var read = _pending[address];
        _pending.Remove(address);
        return read;
    }
}
