namespace WanderLock.Bluetooth;

/// <summary>Why it isn't enough to listen to one maker.</summary>
public enum MakerDoubt
{
    /// <summary>It is enough.</summary>
    None,
    NoDevices,
    /// <summary>A chosen device hasn't been heard for <see cref="MakerFilter.QuietAfter"/>.</summary>
    WentQuiet,
    /// <summary>A chosen device hasn't been heard often enough yet.</summary>
    NotKnownYet,
    /// <summary>A chosen device leaves its maker out too often.</summary>
    MakerMissing,
    DifferentMakers,
}

/// <summary>
/// Works out whether it is enough to listen to one maker's devices to follow the chosen ones. Each signal from a device
/// nearby costs the system processor time, and most come from devices nobody chose. Missing a chosen device would be
/// worse, so a maker counts only once every chosen device was heard often enough, almost always with that maker's
/// company ID, and no longer once one of them has gone quiet.
/// </summary>
public sealed class MakerFilter
{
    /// <summary>The signals heard from a device before its maker counts.</summary>
    public const int SignalsNeeded = 20;

    /// <summary>How many of its signals must name the maker. Phones leave it out of an answer to a scan now and then.</summary>
    private const double ShareNeeded = 0.9;

    /// <summary>After this long without a signal, a device has to be got to know again.</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromSeconds(15);

    private sealed class Heard
    {
        public int Signals;
        public TimeSpan LastAt;
        public readonly Dictionary<ushort, int> Makers = [];
    }

    private readonly Dictionary<Guid, Heard> _heard = [];
    private readonly HashSet<Guid> _quiet = []; // heard before, but not lately

    /// <summary>Note a signal from a chosen device, with the company IDs in it.</summary>
    public void Observe(Guid device, IEnumerable<ushort>? makers, TimeSpan now)
    {
        if (!_heard.TryGetValue(device, out var heard))
        {
            _heard[device] = heard = new Heard();
            _quiet.Remove(device);
        }
        heard.Signals++;
        heard.LastAt = now;
        foreach (var maker in makers ?? [])
            heard.Makers[maker] = heard.Makers.GetValueOrDefault(maker) + 1;
    }

    /// <summary>The one maker of all these devices, or null to listen to everything.</summary>
    public ushort? MakerOf(IReadOnlyCollection<Guid> devices, TimeSpan now)
    {
        foreach (var quiet in _heard.Where(kv => now - kv.Value.LastAt > QuietAfter).Select(kv => kv.Key).ToList())
        {
            _heard.Remove(quiet);
            _quiet.Add(quiet);
        }

        var makers = devices.Select(MakerOf).Distinct().ToList();
        return makers.Count == 1 ? makers[0] : null;
    }

    /// <summary>Why <see cref="MakerOf(IReadOnlyCollection{Guid}, TimeSpan)"/> just gave no maker for these devices, for the log.</summary>
    public MakerDoubt DoubtAbout(IReadOnlyCollection<Guid> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count == 0)
            return MakerDoubt.NoDevices;
        if (devices.Any(_quiet.Contains))
            return MakerDoubt.WentQuiet;
        if (devices.Any(d => !IsKnown(d)))
            return MakerDoubt.NotKnownYet;
        if (devices.Any(d => MakerOf(d) is null))
            return MakerDoubt.MakerMissing;
        return devices.Select(MakerOf).Distinct().Count() > 1 ? MakerDoubt.DifferentMakers : MakerDoubt.None;
    }

    /// <summary>Forget every device, as when scanning starts again.</summary>
    public void Clear()
    {
        _heard.Clear();
        _quiet.Clear();
    }

    private bool IsKnown(Guid device) => _heard.TryGetValue(device, out var heard) && heard.Signals >= SignalsNeeded;

    private ushort? MakerOf(Guid device) =>
        _heard.TryGetValue(device, out var heard) && heard.Signals >= SignalsNeeded
            ? heard.Makers.Where(m => m.Value >= ShareNeeded * heard.Signals).Select(m => (ushort?)m.Key).FirstOrDefault()
            : null;
}
