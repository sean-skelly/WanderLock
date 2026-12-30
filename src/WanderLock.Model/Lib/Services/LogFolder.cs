namespace WanderLock.Services;

/// <summary>The folder with the app's logs, for the About window's Open Logs.</summary>
public interface ILogFolder
{
    /// <summary>Show it in the file manager.</summary>
    void Open();
}

/// <param name="opener">Opens a folder as it opens a web page: in the program Windows has for it.</param>
public sealed class LogFolder(string path, IUrlOpener opener) : ILogFolder
{
    private readonly string _path = path ?? throw new ArgumentNullException(nameof(path));
    private readonly IUrlOpener _opener = opener ?? throw new ArgumentNullException(nameof(opener));

    public void Open()
    {
        try
        {
            Directory.CreateDirectory(_path); // nothing is logged yet, or the log is off
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // no folder, so no logs to show either
        }
        _opener.Open(_path);
    }
}
