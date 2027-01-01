using System.Text;

namespace WanderLock.Services;

/// <summary>
/// Keeps the settings in a file. A crash or a power cut while saving never damages it: a new file is written beside it
/// and then takes its place, so there is always all of the old settings or all of the new ones.
/// </summary>
/// <param name="path">The file, which depends on the system, so the front end chooses it (<c>WindowsAppFiles</c>). Its
/// folder is made when the settings are first saved.</param>
/// <param name="wait">Waits between the tries to read a file that another program holds; <see cref="Thread.Sleep(TimeSpan)"/>
/// by default.</param>
public sealed class SettingsFile(string path, Action<TimeSpan>? wait = null) : ISettingsStore
{
    private const int ReadTries = 5;
    private static readonly TimeSpan BetweenReads = TimeSpan.FromMilliseconds(200);

    private readonly string _path = path ?? throw new ArgumentNullException(nameof(path));
    private readonly string _newPath = path + ".new";
    private readonly Action<TimeSpan> _wait = wait ?? Thread.Sleep;
    private readonly Lock _lock = new();

    /// <summary>
    /// Read the file; tried again for a moment if another program holds it, as a backup or a virus scan may when the user
    /// signs in. Without that, the app would run on its defaults, with no devices.
    /// </summary>
    public string? Read()
    {
        lock (_lock)
        {
            for (var tries = 1; ; tries++)
            {
                try
                {
                    return File.Exists(_path) ? File.ReadAllText(_path) : null;
                }
                catch (IOException) when (tries < ReadTries)
                {
                    _wait(BetweenReads);
                }
            }
        }
    }

    /// <summary>
    /// The backup is beside the file, called <c>settings.unreadable.json</c>, or <c>settings.previous.json</c> for those of
    /// an earlier version.
    /// </summary>
    public void MakeBackup(SettingsBackup kind)
    {
        var name = kind == SettingsBackup.EarlierVersion ? ".previous" : ".unreadable";
        lock (_lock)
        {
            if (File.Exists(_path))
                File.Copy(_path, Path.ChangeExtension(_path, name + Path.GetExtension(_path)), overwrite: true);
        }
    }

    public void Write(string json)
    {
        lock (_lock)
        {
            var folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            using (var file = new FileStream(_newPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(Encoding.UTF8.GetBytes(json));
                file.Flush(flushToDisk: true); // before it takes the old one's place, or a power cut could leave it empty
            }
            if (File.Exists(_path))
                File.Replace(_newPath, _path, destinationBackupFileName: null, ignoreMetadataErrors: true); // works while others read it, unlike Move
            else
                File.Move(_newPath, _path);
        }
    }
}
