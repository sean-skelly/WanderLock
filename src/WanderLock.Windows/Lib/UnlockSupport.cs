using System.Security.Cryptography;

namespace WanderLock.Windows;

/// <summary>
/// Whether the sign-in plug-in is installed, whether this copy of the app can work with it, and whether it carries a newer
/// one, by the plug-in's own version (<see cref="PlugInVersion"/>). The tray menu asks every second while it is open, so
/// the carried plug-in is read once, and the installed one again only when its size or time changes.
/// </summary>
/// <param name="installer">Knows where the plug-in is installed.</param>
/// <param name="openCarried">Opens the plug-in this app would install; null if it carries none (a build not published
/// for a runtime), and then there is nothing to update to.</param>
/// <param name="carried">The carried plug-in's version.</param>
/// <param name="required">The plug-in version this app needs, major and minor.</param>
/// <param name="isDevelopmentBuild">Offer another build of the same version too, compared by SHA-256, for work on the
/// plug-in. Any two builds differ, so for users that would be an update without a change.</param>
/// <param name="versionOf">Reads a file's version (default <see cref="PlugInVersion.Of"/>).</param>
public sealed class UnlockSupport(UnlockSupportInstaller installer, Func<Stream?> openCarried, Version carried, Version required,
    bool isDevelopmentBuild, Func<string, Version>? versionOf = null) : IUnlockSupport
{
    /// <summary>What an installed plug-in is, read from its file.</summary>
    private sealed record Build(Version Version, byte[] Hash);

    private readonly UnlockSupportInstaller _installer = installer ?? throw new ArgumentNullException(nameof(installer));
    private readonly Func<Stream?> _openCarried = openCarried ?? throw new ArgumentNullException(nameof(openCarried));
    private readonly Version _required = required ?? throw new ArgumentNullException(nameof(required));
    private readonly Func<string, Version> _versionOf = versionOf ?? PlugInVersion.Of;

    private byte[]? _carriedHash; // null until read; empty if the app carries none
    private (string Path, long Length, DateTime Written) _readFile;
    private Build? _readBuild;

    public bool IsInstalled => _installer.IsInstalled;

    public bool HasUpdate => Installed() is { } installed && HasUpdateFor(installed);

    public bool RequiresUpdate => Installed() is { } installed && !Works(installed);

    public Version CarriedVersion { get; } = carried ?? throw new ArgumentNullException(nameof(carried));

    /// <summary>The installation in a few words, with the versions, for the log.</summary>
    public string Description =>
        !IsInstalled ? "not installed"
        : Installed() is not { } installed ? "installed (version unknown)"
        : !Works(installed) ? $"installed, but needs an update ({installed.Version}, this app needs {_required})"
        : !HasUpdateFor(installed) ? $"installed ({installed.Version})"
        : installed.Version == CarriedVersion ? $"installed ({installed.Version}, another build)"
        : $"installed ({installed.Version}, this app has {CarriedVersion})";

    private bool Works(Build installed) => PlugInVersion.Works(installed.Version, _required);

    private bool HasUpdateFor(Build installed)
    {
        _carriedHash ??= HashCarried();
        if (_carriedHash.Length == 0)
            return false;
        return CarriedVersion > installed.Version
            || (isDevelopmentBuild && !installed.Hash.AsSpan().SequenceEqual(_carriedHash));
    }

    private byte[] HashCarried()
    {
        using var stream = _openCarried();
        return stream is null ? [] : SHA256.HashData(stream);
    }

    /// <summary>The installed plug-in, read again only when its file changes; null if there is none or it can't be read.</summary>
    private Build? Installed()
    {
        var path = _installer.InstalledDll;
        if (path.Length == 0)
            return null;
        try
        {
            var info = new FileInfo(path);
            var file = (path, info.Length, info.LastWriteTimeUtc);
            if (file != _readFile)
            {
                using var stream = File.OpenRead(path);
                _readBuild = new Build(_versionOf(path), SHA256.HashData(stream));
                _readFile = file;
            }
            return _readBuild;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
