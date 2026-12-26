using System.Security.Cryptography;

namespace BLEUnlock.Windows;

/// <summary>
/// Whether the sign-in plug-in is installed, and whether it is the one this copy of the app carries, compared by
/// SHA-256. The tray menu asks every second while it is open, so the carried plug-in is read once, and the installed one
/// again only when its size or time changes.
/// </summary>
/// <param name="installer">Knows where the plug-in is installed.</param>
/// <param name="openCarried">Opens the plug-in this app would install; null if it carries none (a build not published
/// for a runtime), and then there is nothing to update to.</param>
public sealed class UnlockSupport(UnlockSupportInstaller installer, Func<Stream?> openCarried) : IUnlockSupport
{
    private readonly UnlockSupportInstaller _installer = installer ?? throw new ArgumentNullException(nameof(installer));
    private readonly Func<Stream?> _openCarried = openCarried ?? throw new ArgumentNullException(nameof(openCarried));

    private byte[]? _carriedHash; // null until read; empty if the app carries none
    private (string Path, long Length, DateTime Written) _hashedFile;
    private byte[] _installedHash = [];

    public bool IsInstalled => _installer.IsInstalled;

    public bool NeedsUpdate
    {
        get
        {
            var installed = _installer.InstalledDll;
            if (installed.Length == 0)
                return false;

            _carriedHash ??= HashCarried();
            if (_carriedHash.Length == 0)
                return false;

            var installedHash = HashInstalled(installed);
            return installedHash.Length > 0 && !installedHash.AsSpan().SequenceEqual(_carriedHash);
        }
    }

    private byte[] HashCarried()
    {
        using var stream = _openCarried();
        return stream is null ? [] : SHA256.HashData(stream);
    }

    /// <summary>The installed file's hash, worked out again only when the file changes; empty if it can't be read.</summary>
    private byte[] HashInstalled(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var file = (path, info.Length, info.LastWriteTimeUtc);
            if (file != _hashedFile)
            {
                using var stream = File.OpenRead(path);
                _installedHash = SHA256.HashData(stream);
                _hashedFile = file;
            }
            return _installedHash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
