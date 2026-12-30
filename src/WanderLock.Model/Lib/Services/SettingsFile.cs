namespace WanderLock.Services;

/// <summary>Keeps the settings in a file.</summary>
/// <param name="path">The file, which depends on the system, so the front end chooses it (<c>WindowsAppFiles</c>). Its
/// folder is made when the settings are first saved.</param>
public sealed class SettingsFile(string path) : ISettingsStore
{
    private readonly string _path = path ?? throw new ArgumentNullException(nameof(path));
    private readonly Lock _lock = new();

    public string? Read()
    {
        lock (_lock)
        {
            return File.Exists(_path) ? File.ReadAllText(_path) : null;
        }
    }

    public void Write(string json)
    {
        lock (_lock)
        {
            var folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            File.WriteAllText(_path, json);
        }
    }
}
