using CommunityToolkit.Mvvm.Input;

namespace WanderLock.ViewModel;

/// <summary>
/// The About window (macOS <c>AboutBox</c>): name and version, credits for the macOS app and its fork with
/// links, the MIT licence notice they ask to keep, and the macOS box's Visit Homepage and Release Notes. Open Logs is new
/// here: people can attach them when they report a problem.
/// </summary>
public sealed class AboutViewModel
{
    public const string HomepageUrl = "https://github.com/sean-skelly/WanderLock";
    public const string ReleaseNotesUrl = HomepageUrl + "/releases";
    public const string OriginalUrl = "https://github.com/ts1/BLEUnlock";
    public const string ForkUrl = "https://github.com/Skyearn/BLEUnlock";

    private readonly IStrings _strings;

    /// <param name="version">This build's version, e.g. "1.0.0".</param>
    /// <param name="notices">The licenses of the work of others in this front end's app.</param>
    public AboutViewModel(IStrings strings, IUrlOpener opener, ILogFolder logs, string version, string notices)
    {
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentNullException.ThrowIfNull(logs);
        Version = version ?? throw new ArgumentNullException(nameof(version));
        NoticesText = notices ?? throw new ArgumentNullException(nameof(notices));

        OpenHomepageCommand = new RelayCommand(() => opener.Open(HomepageUrl));
        OpenReleaseNotesCommand = new RelayCommand(() => opener.Open(ReleaseNotesUrl));
        OpenLogsCommand = new RelayCommand(logs.Open);
        OpenOriginalCommand = new RelayCommand(() => opener.Open(OriginalUrl));
        OpenForkCommand = new RelayCommand(() => opener.Open(ForkUrl));
    }

    public string Version { get; }

    public string Title => _strings[Text.About];
    public string Name => AppInfo.Name;
    public string VersionText => _strings.Format(Text.AboutVersion, Version);
    public string Description => _strings[Text.AboutDescription];
    public string Credit => _strings[Text.AboutCredit];
    public string OriginalText => _strings[Text.AboutOriginal];
    public string ForkText => _strings[Text.AboutFork];
    public string HomepageText => _strings[Text.VisitHomepage];
    public string ReleaseNotesText => _strings[Text.ReleaseNotes];
    public string LogsText => _strings[Text.OpenLogs];
    public string LicenseHeading => _strings[Text.License];
    public string CloseText => _strings[Text.Ok];

    /// <summary>The repository's LICENSE: the MIT notice of the macOS authors and of this port, kept with every copy.</summary>
    public string LicenseText => AppInfo.License;

    public string NoticesHeading => _strings[Text.ThirdPartyNotices];
    /// <summary>The licenses of the work of others in the app. They differ per front end, so it gives them; always in English.</summary>
    public string NoticesText { get; }

    public IRelayCommand OpenHomepageCommand { get; }
    public IRelayCommand OpenReleaseNotesCommand { get; }
    public IRelayCommand OpenLogsCommand { get; }
    public IRelayCommand OpenOriginalCommand { get; }
    public IRelayCommand OpenForkCommand { get; }
}
