using System.Globalization;

namespace WanderLock.Test.Services;

/// <summary>
/// Log lines look the same in every language, so that anyone can read and search them: Swedish, for one, writes −72 with
/// a minus sign that isn't a hyphen, and Finnish the time as 17.21.02.
/// </summary>
public sealed class LogCultureTests : IDisposable
{
    private static readonly Guid Phone = Guid.NewGuid();

    private readonly CultureInfo _before = CultureInfo.CurrentCulture;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"WanderLock.Tests.{Guid.NewGuid():N}");
    private readonly List<string> _lines = [];
    private readonly Mock<ILog> _log = new();

    public LogCultureTests()
    {
        _log.Setup(l => l.Write(It.IsAny<LogDetail>(), It.IsAny<string>())).Callback((LogDetail _, string line) => _lines.Add(line));
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "\u2212";
        culture.DateTimeFormat.TimeSeparator = ".";
        culture.DateTimeFormat.DateSeparator = "/";
        CultureInfo.CurrentCulture = culture;
        Assert.Equal("\u221272", $"{-72}"); // or the tests below prove nothing
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _before;
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Locks()
    {
        var settings = new Settings { AwayRssiThreshold = -70, BackRssiThreshold = -65 };
        var automation = new AutomationLog(_log.Object, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromSeconds(1234.5)),
            new ProximityMonitor(() => TimeSpan.Zero, settings), () => settings, new DeviceNumbers());

        automation.AutomaticallyLocked(new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72));

        Assert.Equal(["Locked: device 1 away, -72 dBm (limit -70 dBm), PC idle for 1234 s"], _lines);
    }

    [Fact]
    public void Signal()
    {
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, new Settings());
        monitor.SetMonitoredDevices([Phone]);
        monitor.OnSample(Phone, -72);
        var signal = new SignalLog(_log.Object, monitor, new DeviceNumbers(), () => 0);
        signal.OnSample(new RssiSample(Phone, -72));
        signal.OnSample(new RssiSample(Phone, -75));

        signal.Tick();
        now += SignalLog.Interval;
        signal.Tick();

        Assert.Equal(["device 1 counts as present, -72 dBm",
            "Signal: device 1 -72 dBm (present), 2 readings from -72 to -75, longest gap 10 s"], _lines);
    }

    [Fact]
    public void Settings() => Assert.StartsWith("BackRssiThreshold -60, AwayRssiThreshold -80, ", SettingsText.All(new Settings()));

    [Fact]
    public void Times()
    {
        new FileLog(_folder, () => new DateTime(2026, 12, 28, 17, 21, 2), () => LogDetail.Normal, () => []).Info($"Locked");

        var file = Assert.Single(Directory.GetFiles(_folder));
        Assert.Equal("WanderLock-2026-12-28.log", Path.GetFileName(file));
        Assert.StartsWith("2026-12-28 17:21:02 ", File.ReadAllText(file));
    }
}
