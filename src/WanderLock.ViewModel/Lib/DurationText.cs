namespace WanderLock.ViewModel;

/// <summary>Durations as the tray menu shows them: "30 seconds", "1 minute".</summary>
internal static class DurationText
{
#pragma warning disable IDE0055 // aligned by hand
    public static string Duration(this IStrings strings, int seconds) => seconds switch
    {
        60                          => $"1 {strings[Text.Minute]}",
        > 60 when seconds % 60 == 0 => $"{seconds / 60} {strings[Text.Minutes]}",
        _                           => $"{seconds} {strings[Text.Seconds]}",
    };
#pragma warning restore IDE0055
}
