namespace BLEUnlock.Services;

/// <summary>
/// Asks the nearby devices that only say "iPhone, iPad or Mac" for their name and model, once, when the user wants to
/// know (PLAN §2 "Identify Nearby Devices"). One at a time, strongest first, as each takes a connection of several
/// seconds. The answers are kept by <see cref="IBleService"/>, in memory only. Used from one thread (the UI thread in
/// the app).
/// </summary>
public sealed class NearbyIdentifier(IBleService ble)
{
    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private CancellationTokenSource? _stop;

    public bool IsRunning => _stop is not null;

    /// <summary>Which device is being asked, from 1, of <see cref="Total"/>.</summary>
    public int Position { get; private set; }

    public int Total { get; private set; }

    /// <summary>The latest request (tests wait for it).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Whether there is a device to ask, and no request is running.</summary>
    /// <param name="minimumRssi">The weakest signal listed, or null for no minimum.</param>
    public bool CanStart(int? minimumRssi) => !IsRunning && CountToAsk(minimumRssi) > 0;

    /// <summary>How many devices nearby would be asked now.</summary>
    /// <param name="minimumRssi">As for <see cref="CanStart"/>.</param>
    public int CountToAsk(int? minimumRssi) => ToAsk(minimumRssi).Count();

    /// <summary>Ask the devices nearby now; those found later wait for the next request.</summary>
    public void Start(int? minimumRssi)
    {
        if (IsRunning)
            return;
        var devices = ToAsk(minimumRssi).Select(d => d.Uuid).ToList();
        if (devices.Count > 0)
            Running = AskAsync(devices, _stop = new CancellationTokenSource());
    }

    /// <summary>Stop asking, also the device being asked; answers already given are kept.</summary>
    public void Stop() => _stop?.Cancel();

    // As weak as the user lists, though weak devices often don't answer. Monitored devices are known already, and a
    // connection can pause their signal.
    private IEnumerable<Device> ToAsk(int? minimumRssi) => _ble.GetNearbyDevices()
        .Where(d => d is { CanIdentify: true, IsMonitored: false } && (minimumRssi is not { } minimum || d.Rssi >= minimum));

    private async Task AskAsync(List<Guid> devices, CancellationTokenSource stop)
    {
        Total = devices.Count;
        try
        {
            for (var index = 0; index < devices.Count && !stop.IsCancellationRequested; index++)
            {
                Position = index + 1;
                await _ble.ReadDeviceNameAsync(devices[index], stop.Token);
            }
        }
        finally
        {
            _stop = null;
            stop.Dispose();
        }
    }
}
