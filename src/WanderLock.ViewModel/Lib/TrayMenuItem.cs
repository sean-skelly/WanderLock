namespace WanderLock.ViewModel;

/// <summary>
/// One entry in the tray menu. The view renders these and calls <see cref="Invoke"/> on click.
/// </summary>
/// <param name="key">Identifies the entry across rebuilds, for live updates; defaults to <paramref name="text"/>.</param>
/// <param name="isListEntry">A device entry: new ones are added after the shown ones while the menu is open.</param>
/// <param name="toolTip">Shown when hovering over the entry; empty for none.</param>
/// <param name="isDimmed">Shown in grey but still selectable (devices with rotating addresses, as on macOS).</param>
/// <param name="staysOpen">The menu stays open after a click, for a group whose boxes are ticked together.</param>
public sealed class TrayMenuItem(string text, Action? invoke = null, bool isEnabled = true, bool isChecked = false,
    IReadOnlyList<TrayMenuItem>? children = null, string? key = null, bool isListEntry = false, string toolTip = "",
    bool isDimmed = false, bool staysOpen = false)
{
    private readonly Action? _invoke = invoke;

    /// <param name="key">Must be unique among its siblings.</param>
    public static TrayMenuItem Separator(string key) => new("", isEnabled: false, key: key) { IsSeparator = true };

    /// <summary>A disabled line of information.</summary>
    public static TrayMenuItem Label(string text, string? key = null) => new(text, isEnabled: false, key: key);

    /// <summary>One of a group of checkboxes. The menu stays open, so several can be ticked in one go.</summary>
    /// <param name="key">Needed if the text changes (see <see cref="Key"/>).</param>
    public static TrayMenuItem Checkbox(string text, bool isChecked, Action toggle, bool isEnabled = true, string? key = null,
        string toolTip = "") =>
        new(text, toggle, isEnabled, isChecked, key: key, toolTip: toolTip, staysOpen: true);

    /// <summary>Stable identity among siblings: the text for fixed entries, a fixed key for changing ones.</summary>
    public string Key { get; } = key ?? text;

    public bool IsListEntry { get; } = isListEntry;

    public string Text { get; } = text;
    public bool IsEnabled { get; } = isEnabled;
    public bool IsChecked { get; } = isChecked;
    public bool IsSeparator { get; private init; }
    public string ToolTip { get; } = toolTip;
    public bool IsDimmed { get; } = isDimmed;
    public bool StaysOpen { get; } = staysOpen;
    public IReadOnlyList<TrayMenuItem> Children { get; } = children ?? [];

    public void Invoke() => _invoke?.Invoke();
}
