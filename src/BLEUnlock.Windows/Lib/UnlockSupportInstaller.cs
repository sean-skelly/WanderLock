using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BLEUnlock.Windows.CredentialProvider;
using Microsoft.Win32;

namespace BLEUnlock.Windows;

/// <summary>
/// Installs and removes the sign-in plug-in (PLAN §6 decision 13): copies the native DLL to an admin-only
/// folder (it runs as SYSTEM in LogonUI, so a user-writable copy would let any program take over the lock
/// screen) and registers it as a COM class and a credential provider. Needs administrator rights: the app
/// runs it from an elevated copy of itself (<c>--install-unlock-support</c>, <c>--uninstall-unlock-support</c>).
/// </summary>
public sealed partial class UnlockSupportInstaller
{
    public const string DllName = "BLEUnlockWin.CredentialProvider.dll";
    private const string Title = "BLE Unlock Win";

    private readonly RegistryKey _hive;
    private readonly string _root;
    private readonly string _installFolder;

    /// <param name="hive">HKLM in the app; tests use HKCU.</param>
    /// <param name="root">A prefix under the hive; empty in the app.</param>
    /// <param name="installFolder">Where the DLL goes; <c>Program Files\BLEUnlockWin</c> in the app.</param>
    public UnlockSupportInstaller(RegistryKey hive, string root, string installFolder)
    {
        _hive = hive ?? throw new ArgumentNullException(nameof(hive));
        _root = root ?? throw new ArgumentNullException(nameof(root));
        ArgumentException.ThrowIfNullOrEmpty(installFolder);
        _installFolder = installFolder;
    }

    /// <summary>The real location: HKLM, and <c>C:\Program Files\BLEUnlockWin</c>.</summary>
    public static UnlockSupportInstaller ForThisComputer() => new(Registry.LocalMachine, "",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BLEUnlockWin"));

    /// <summary>Where the native build is looked for by default: <c>native\</c> next to the app.</summary>
    public static string DefaultSource => Path.Combine(AppContext.BaseDirectory, "native", DllName);

    private static string Clsid => Exports.ProviderClsid.ToString("B").ToUpperInvariant();

    private string ProviderKey => Join($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}");

    private string ClassKey => Join($@"SOFTWARE\Classes\CLSID\{Clsid}");

    private string InstalledDll => Path.Combine(_installFolder, DllName);

    private string Join(string path) => _root.Length == 0 ? path : $@"{_root}\{path}";

    /// <summary>Registered, and the registered DLL is there.</summary>
    public bool IsInstalled => RegisteredDll().Length > 0;

    /// <summary>
    /// Installed, but not the plug-in this app carries: the app was updated and the plug-in wasn't, so it should
    /// be installed again. False when it isn't installed, or when the app carries none (a build not published for
    /// a runtime). The carried plug-in is read once, and the installed one again only when its size or time
    /// changes: the tray menu asks every second while it is open.
    /// </summary>
    /// <param name="carried">Opens the plug-in this app would install (<c>BundledUnlockSupport.Open</c>), or null.</param>
    public bool IsOutdated(Func<Stream?> carried)
    {
        ArgumentNullException.ThrowIfNull(carried);
        var installed = RegisteredDll();
        if (installed.Length == 0)
            return false;

        if (!_carriedHashed)
        {
            using (var stream = carried())
                _carriedHash = stream is null ? [] : SHA256.HashData(stream);
            _carriedHashed = true;
        }
        if (_carriedHash.Length == 0)
            return false;

        var installedHash = HashOf(installed);
        return installedHash.Length > 0 && !installedHash.AsSpan().SequenceEqual(_carriedHash);
    }

    private bool _carriedHashed;
    private byte[] _carriedHash = [];
    private (string Path, long Length, DateTime Written) _hashedFile;
    private byte[] _installedHash = [];

    /// <summary>The installed file's SHA-256, worked out again only when the file changes; empty if it can't be read.</summary>
    private byte[] HashOf(string path)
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

    /// <summary>The registered DLL's path, if the plug-in is registered and the DLL is there; otherwise "".</summary>
    private string RegisteredDll()
    {
        try
        {
            using var provider = _hive.OpenSubKey(ProviderKey);
            using var server = _hive.OpenSubKey($@"{ClassKey}\InprocServer32");
            return provider is not null && server?.GetValue("") is string path && File.Exists(path) ? path : "";
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return "";
        }
    }

    /// <summary>Copy <paramref name="nativeDll"/> into place and register it.</summary>
    /// <exception cref="InvalidOperationException">The file is a .NET assembly, not the native build.</exception>
    public void Install(string nativeDll)
    {
        if (!File.Exists(nativeDll))
            throw new FileNotFoundException("The sign-in plug-in was not found.", nativeDll);
        using var stream = File.OpenRead(nativeDll);
        Install(stream);
    }

    /// <summary>
    /// Write the plug-in from <paramref name="nativeDll"/> straight into the admin-only folder and register it.
    /// The single exe installs from its embedded copy this way, with no temporary file another program could swap.
    /// </summary>
    /// <exception cref="InvalidOperationException">The data is a .NET assembly, not the native build.</exception>
    public void Install(Stream nativeDll)
    {
        ArgumentNullException.ThrowIfNull(nativeDll);
        var image = ReadAll(nativeDll);
        if (IsManagedAssembly(image))
            throw new InvalidOperationException(
                "This is the .NET build of the sign-in plug-in; install its native build (dotnet publish -r win-x64).");

        Directory.CreateDirectory(_installFolder);
        File.WriteAllBytes(InstalledDll, image);

        using (var provider = _hive.CreateSubKey(ProviderKey))
            provider.SetValue("", Title);
        using (var server = _hive.CreateSubKey(ClassKey))
            server.SetValue("", Title);
        using var inproc = _hive.CreateSubKey($@"{ClassKey}\InprocServer32");
        inproc.SetValue("", InstalledDll);
        inproc.SetValue("ThreadingModel", "Apartment");
    }

    /// <summary>Unregister and delete the DLL (at the next restart if the lock screen still has it loaded).</summary>
    public void Uninstall()
    {
        _hive.DeleteSubKeyTree(ProviderKey, throwOnMissingSubKey: false);
        _hive.DeleteSubKeyTree(ClassKey, throwOnMissingSubKey: false);
        if (!File.Exists(InstalledDll))
            return;
        try
        {
            File.Delete(InstalledDll);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MoveFileEx(InstalledDll, null, MoveFileDelayUntilReboot);
        }
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Whether the image has .NET metadata (the plug-in's normal build), which LogonUI must never get.</summary>
    private static bool IsManagedAssembly(byte[] image)
    {
        try
        {
            using var reader = new PEReader(new MemoryStream(image, writable: false));
            return reader.PEHeaders.CorHeader is not null;
        }
        catch (BadImageFormatException)
        {
            return false; // not a full PE image (tests use a stand-in); LoadLibrary decides later
        }
    }

    private const int MoveFileDelayUntilReboot = 4;

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string existing, string? replacement, int flags);
}
