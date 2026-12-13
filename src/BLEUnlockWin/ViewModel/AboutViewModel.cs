using BLEUnlockWin.Localization;
using CommunityToolkit.Mvvm.Input;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// The About window (macOS <c>AboutBox</c>): name and version, credits for the macOS app and its fork with
/// links, the MIT licence notice they ask to keep, and the macOS box's Visit Homepage and Release Notes.
/// </summary>
public sealed class AboutViewModel
{
    public const string HomepageUrl = "https://github.com/sean-skelly/BLEUnlockWin";
    public const string ReleaseNotesUrl = HomepageUrl + "/releases";
    public const string OriginalUrl = "https://github.com/ts1/BLEUnlock";
    public const string ForkUrl = "https://github.com/Skyearn/BLEUnlock";

    private readonly IStrings _strings;

    /// <param name="version">This build's version, e.g. <see cref="AppInfo.Version"/>.</param>
    public AboutViewModel(IStrings strings, IUrlOpener opener, string version)
    {
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        ArgumentNullException.ThrowIfNull(opener);
        Version = version ?? throw new ArgumentNullException(nameof(version));

        OpenHomepageCommand = new RelayCommand(() => opener.Open(HomepageUrl));
        OpenReleaseNotesCommand = new RelayCommand(() => opener.Open(ReleaseNotesUrl));
        OpenOriginalCommand = new RelayCommand(() => opener.Open(OriginalUrl));
        OpenForkCommand = new RelayCommand(() => opener.Open(ForkUrl));
    }

    public string Version { get; }

    public string Title => _strings.T("about");
    public string Name => AppInfo.Name;
    public string VersionText => _strings.T("about_version", Version);
    public string Description => _strings.T("about_description");
    public string Credit => _strings.T("about_credit");
    public string OriginalText => _strings.T("about_original");
    public string ForkText => _strings.T("about_fork");
    public string HomepageText => _strings.T("visit_homepage");
    public string ReleaseNotesText => _strings.T("release_notes");
    public string LicenseHeading => _strings.T("license");
    public string CloseText => _strings.T("ok");

    /// <summary>The repository's LICENSE: the macOS authors' MIT notice, kept with every copy.</summary>
    public string LicenseText => AppInfo.License;

    public IRelayCommand OpenHomepageCommand { get; }
    public IRelayCommand OpenReleaseNotesCommand { get; }
    public IRelayCommand OpenOriginalCommand { get; }
    public IRelayCommand OpenForkCommand { get; }
}
