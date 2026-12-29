using System.Globalization;
using System.Text.RegularExpressions;

namespace BLEUnlock.Services;

/// <summary>
/// Writes the log to a folder: one file a day, <c>BLEUnlockWin-2026-12-28.log</c>, and once that is full another with
/// the time in its name, <c>BLEUnlockWin-2026-12-28_172102.log</c>. Old files are deleted, so the folder never grows
/// beyond <see cref="MaximumFiles"/> times <see cref="MaximumFileSize"/>.
/// </summary>
/// <param name="folder">Made when the first line is written. Where it belongs depends on the system, so the front end
/// chooses it (<c>WindowsLogFolder</c>).</param>
/// <param name="clock">The local time.</param>
/// <param name="chosen">How much the user wants logged, asked for each line.</param>
/// <param name="introduction">What each file goes on with when the app keeps running into it: the version and the settings,
/// since people attach one file, and that may not be the one from when the app started. Empty until there is something
/// to say.</param>
public sealed partial class FileLog(string folder, Func<DateTime> clock, Func<LogDetail> chosen,
    Func<IReadOnlyList<string>> introduction) : ILog
{
    /// <summary>A file this large (bytes) is followed by a new one.</summary>
    public const long MaximumFileSize = 1024 * 1024;

    /// <summary>Files older than this many days are deleted.</summary>
    public const int DaysKept = 31;

    /// <summary>With more files than this, the oldest are deleted.</summary>
    public const int MaximumFiles = 100;

    private const string Prefix = "BLEUnlockWin-";
    private const string DayFormat = "yyyy-MM-dd";

    private readonly string _folder = folder ?? throw new ArgumentNullException(nameof(folder));
    private readonly Func<DateTime> _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly Func<LogDetail> _chosen = chosen ?? throw new ArgumentNullException(nameof(chosen));
    private readonly Func<IReadOnlyList<string>> _introduction = introduction ?? throw new ArgumentNullException(nameof(introduction));
    private readonly Lock _lock = new();
    private string _current = "";
    private DateOnly _day;

    public void Write(LogDetail detail, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (detail == LogDetail.Off || _chosen() < detail)
            return;

        lock (_lock)
        {
            try
            {
                var now = _clock();
                Directory.CreateDirectory(_folder);
                var before = _current;
                var file = FileFor(now);
                var lines = file == before ? [message] : Introduction().Append(message);
                File.AppendAllText(file, string.Concat(lines.Select(line => Line(now, line))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A log that can't be written must never disturb the app.
            }
        }
    }

    /// <summary>
    /// The messages in the newest file, without their times; empty if there is none or it can't be read. Asked before the
    /// first line is written, it is how the last run ended.
    /// </summary>
    public IReadOnlyList<string> NewestMessages()
    {
        lock (_lock)
        {
            try
            {
                return Files() is [.., var newest]
                    ? [.. File.ReadAllLines(newest.Path).Select(line => TimeOfLine().Replace(line, ""))]
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    private IReadOnlyList<string> Introduction()
    {
        try
        {
            return _introduction();
        }
        catch (Exception)
        {
            return []; // whatever it is, the line itself matters more
        }
    }

    private static string Line(DateTime now, string message) => string.Create(CultureInfo.InvariantCulture,
        $"{now:yyyy-MM-dd HH:mm:ss} {message.ReplaceLineEndings(Environment.NewLine + "    ")}{Environment.NewLine}");

    /// <summary>The file to add to; old files are deleted whenever that is another one than before.</summary>
    private string FileFor(DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var before = _current;
        if (_current.Length == 0 || _day != today)
        {
            // After a restart, go on with the day's newest file.
            _current = Files().LastOrDefault(f => f.Day == today).Path ?? PathOf(now, DayFormat);
            _day = today;
        }
        if (IsFull(_current))
            _current = PathOf(now, DayFormat + "_HHmmss");
        if (_current != before)
            DeleteOldFiles(today);
        return _current;
    }

    private string PathOf(DateTime now, string format) =>
        Path.Combine(_folder, Prefix + now.ToString(format, CultureInfo.InvariantCulture) + ".log");

    private static bool IsFull(string path) => new FileInfo(path) is { Exists: true, Length: >= MaximumFileSize };

    /// <summary>The log files, oldest first: their names sort by time.</summary>
    private List<(DateOnly Day, string Path)> Files() =>
    [
        .. Directory.EnumerateFiles(_folder)
            .Select(path => (Match: FileName().Match(Path.GetFileName(path)), Path: path))
            .Where(file => file.Match.Success)
            .Select(file => (IsDay: DateOnly.TryParseExact(file.Match.Groups["day"].Value, DayFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day), Day: day, file.Path))
            .Where(file => file.IsDay)
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => (file.Day, file.Path)),
    ];

    private void DeleteOldFiles(DateOnly today)
    {
        var others = Files().Where(file => file.Path != _current).ToList();
        var tooMany = others.Count - (MaximumFiles - 1); // the current one may not exist yet
        for (var i = 0; i < others.Count; i++)
        {
            if (i >= tooMany && others[i].Day >= today.AddDays(-DaysKept))
                continue;
            try
            {
                File.Delete(others[i].Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Open in another program: the next new file tries again.
            }
        }
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} ", RegexOptions.CultureInvariant)]
    private static partial Regex TimeOfLine();

    /// <summary>Only the log's own files, so that nothing else in the folder is ever deleted.</summary>
    [GeneratedRegex(@"^BLEUnlockWin-(?<day>\d{4}-\d{2}-\d{2})(_\d{6})?\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();
}
