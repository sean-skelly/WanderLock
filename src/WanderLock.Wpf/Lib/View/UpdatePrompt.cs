namespace WanderLock.Wpf.View;

/// <summary>A button of the dialog that offers a newer release.</summary>
public enum UpdateChoice
{
    Download,
    OpenReleases,
    Cancel,
}

/// <summary>
/// What the "update available" dialog says and offers, as the macOS alert: Download (only when the release has a
/// download), Open Releases, and Cancel; and which page each choice opens.
/// </summary>
public static class UpdatePrompt
{
    /// <summary>The dialog's heading, which says whether the update is important.</summary>
    public static TextKey Heading(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsImportant ? Text.ImportantUpdateAvailableTitle : Text.UpdateAvailableTitle;
    }

    public static IReadOnlyList<UpdateChoice> Choices(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.DownloadUrl is null
            ? [UpdateChoice.OpenReleases, UpdateChoice.Cancel]
            : [UpdateChoice.Download, UpdateChoice.OpenReleases, UpdateChoice.Cancel];
    }

    /// <summary>The page to open for <paramref name="choice"/>, or "" for none.</summary>
    public static string UrlFor(UpdateCheckResult result, UpdateChoice choice)
    {
        ArgumentNullException.ThrowIfNull(result);
        var url = choice switch
        {
            UpdateChoice.Download => result.DownloadUrl,
            UpdateChoice.OpenReleases => result.ReleaseUrl,
            _ => null,
        };
        return url?.OriginalString ?? "";
    }
}
