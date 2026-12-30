using System.Text;

namespace WanderLock.Services;

/// <summary>
/// Keeps the settings in a file. A crash or a power cut while saving never damages it: a new file is written beside it
/// and then takes its place, so there is always all of the old settings or all of the new ones.
/// </summary>
/// <param name="path">The file, which depends on the system, so the front end chooses it (<c>WindowsAppFiles</c>). Its
/// folder is made when the settings are first saved.</param>
public sealed class SettingsFile(string path) : ISettingsStore
{
    private readonly string _path = path ?? throw new ArgumentNullException(nameof(path));
    private readonly string _newPath = path + ".new";
    private readonly string _backupPath = Path.ChangeExtension(path, ".unreadable" + Path.GetExtension(path));
    private readonly Lock _lock = new();

    public string? Read()
    {
        lock (_lock)
        {
            return File.Exists(_path) ? File.ReadAllText(_path) : null;
        }
    }

    /// <summary>The backup is beside the file, called <c>settings.unreadable.json</c>.</summary>
    public void MakeBackup()
    {
        lock (_lock)
        {
            if (File.Exists(_path))
                File.Copy(_path, _backupPath, overwrite: true);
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
