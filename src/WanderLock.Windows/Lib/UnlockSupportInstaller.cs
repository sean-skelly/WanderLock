using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using WanderLock.Windows.CredentialProvider;
using Microsoft.Win32;

namespace WanderLock.Windows;

/// <summary>A step of setting up unlocking, for the log: where it failed. The numbers are part of an exit code.</summary>
public enum SetupStep
{
    None = 0,
    ReadingPlugIn = 1,
    CopyingPlugIn = 2,
    RegisteringPlugIn = 3,
    UnregisteringPlugIn = 4,
    OpeningPassword = 5,
    ChangingPassword = 6,
    DeletingPasswords = 7,
}

/// <summary>
/// Installs and removes the sign-in plug-in (DECISIONS.md 13): copies the native DLL to an admin-only
/// folder (it runs as SYSTEM in LogonUI, so a user-writable copy would let any program take over the lock
/// screen) and registers it as a COM class and a credential provider. Needs administrator rights: the app
/// runs it from an elevated copy of itself (<c>--install-unlock-support</c>, <c>--uninstall-unlock-support</c>).
/// </summary>
public sealed partial class UnlockSupportInstaller
{
    public const string DllName = "WanderLock.CredentialProvider.dll";

    private readonly RegistryKey _hive;
    private readonly string _root;
    private readonly string _installFolder;
    private readonly RegistryOptions _registration;

    /// <param name="hive">HKLM in the app; tests use HKCU.</param>
    /// <param name="root">A prefix under the hive; empty in the app.</param>
    /// <param name="installFolder">Where the DLL goes; <c>Program Files\WanderLock</c> in the app.</param>
    /// <param name="untilRestart">Register in memory only: Windows forgets the plug-in at the next restart, before it
    /// shows the sign-in screen, so a plug-in that breaks the lock screen can't keep anyone out for longer.</param>
    public UnlockSupportInstaller(RegistryKey hive, string root, string installFolder, bool untilRestart)
    {
        _hive = hive ?? throw new ArgumentNullException(nameof(hive));
        _root = root ?? throw new ArgumentNullException(nameof(root));
        ArgumentException.ThrowIfNullOrEmpty(installFolder);
        _installFolder = installFolder;
        _registration = untilRestart ? RegistryOptions.Volatile : RegistryOptions.None;
    }

    /// <summary>The real location: HKLM, and <c>C:\Program Files\WanderLock</c>.</summary>
    /// <param name="untilRestart">True in a development build, for testing the plug-in; see the constructor.</param>
    public static UnlockSupportInstaller ForThisComputer(bool untilRestart) => new(Registry.LocalMachine, "",
        PasswordVault.PlugInFolder, untilRestart);

    /// <summary>Where the native build is looked for by default: <c>native\</c> next to the app.</summary>
    public static string DefaultSource => Path.Combine(AppContext.BaseDirectory, "native", DllName);

    private static string Clsid => Exports.ProviderClsid.ToString("B").ToUpperInvariant();

    private string ProviderKey => Join($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{Clsid}");

    private string ClassKey => Join($@"SOFTWARE\Classes\CLSID\{Clsid}");

    private string TargetDll => Path.Combine(_installFolder, DllName);

    private string Join(string path) => _root.Length == 0 ? path : $@"{_root}\{path}";

    /// <summary>Registered, and the registered DLL is there.</summary>
    public bool IsInstalled => InstalledDll.Length > 0;

    /// <summary>
    /// The installed DLL's path, if it is registered and there; otherwise "". Another file registered in its place
    /// doesn't count: the installer always puts the DLL in the same folder.
    /// </summary>
    public string InstalledDll
    {
        get
        {
            try
            {
                using var provider = _hive.OpenSubKey(ProviderKey);
                using var server = _hive.OpenSubKey($@"{ClassKey}\InprocServer32");
                return provider is not null && server?.GetValue("") is string path
                    && path.Equals(TargetDll, StringComparison.OrdinalIgnoreCase) && File.Exists(TargetDll) ? TargetDll : "";
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                return "";
            }
        }
    }

    /// <summary>Copy <paramref name="nativeDll"/> into place and register it.</summary>
    /// <param name="reached">Told each step before it starts.</param>
    /// <exception cref="InvalidOperationException">The file is a .NET assembly, not the native build.</exception>
    public void Install(string nativeDll, Action<SetupStep>? reached = null)
    {
        if (!File.Exists(nativeDll))
            throw new FileNotFoundException("The sign-in plug-in was not found.", nativeDll);
        using var stream = File.OpenRead(nativeDll);
        Install(stream, reached);
    }

    /// <summary>
    /// Write the plug-in from <paramref name="nativeDll"/> straight into the admin-only folder and register it.
    /// The single exe installs from its embedded copy this way, with no temporary file another program could swap.
    /// </summary>
    /// <exception cref="InvalidOperationException">The data is a .NET assembly, not the native build.</exception>
    public void Install(Stream nativeDll, Action<SetupStep>? reached = null)
    {
        ArgumentNullException.ThrowIfNull(nativeDll);
        reached?.Invoke(SetupStep.ReadingPlugIn);
        var image = ReadAll(nativeDll);
        if (IsManagedAssembly(image))
            throw new InvalidOperationException(
                "This is the .NET build of the sign-in plug-in; install its native build (dotnet publish -r win-x64).");

        reached?.Invoke(SetupStep.CopyingPlugIn);
        Directory.CreateDirectory(_installFolder);
        File.WriteAllBytes(TargetDll, image);

        reached?.Invoke(SetupStep.RegisteringPlugIn);
        // Anew: Windows ignores "in memory only" for a key that exists already, and refuses a lasting key in one that is.
        Unregister();
        using (var server = _hive.CreateSubKey(ClassKey, writable: true, _registration))
            server.SetValue("", AppInfo.Name);
        using (var inproc = _hive.CreateSubKey($@"{ClassKey}\InprocServer32", writable: true, _registration))
        {
            inproc.SetValue("", TargetDll);
            inproc.SetValue("ThreadingModel", "Apartment");
        }
        // Last: from here on LogonUI loads the plug-in.
        using var provider = _hive.CreateSubKey(ProviderKey, writable: true, _registration);
        provider.SetValue("", AppInfo.Name);
    }

    /// <summary>Unregister and delete the DLL (at the next restart if the lock screen still has it loaded).</summary>
    /// <param name="reached">Told each step before it starts.</param>
    public void Uninstall(Action<SetupStep>? reached = null)
    {
        reached?.Invoke(SetupStep.UnregisteringPlugIn);
        Unregister();
        if (!File.Exists(TargetDll))
            return;
        try
        {
            File.Delete(TargetDll);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MoveFileEx(TargetDll, null, MoveFileDelayUntilReboot);
        }
    }

    private void Unregister()
    {
        _hive.DeleteSubKeyTree(ProviderKey, throwOnMissingSubKey: false);
        _hive.DeleteSubKeyTree(ClassKey, throwOnMissingSubKey: false);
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
