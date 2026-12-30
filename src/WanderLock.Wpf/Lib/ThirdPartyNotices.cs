using System.IO;

namespace WanderLock.Wpf;

/// <summary>
/// The licenses of the work of others inside the exe, .NET for example: the repository's THIRD-PARTY-NOTICES.txt,
/// embedded because they have to go along with the app, and most people only download the exe.
/// </summary>
public static class ThirdPartyNotices
{
    private const string ResourceName = "THIRD-PARTY-NOTICES.txt";

    /// <summary>The whole text, read anew each time: only the About window needs it.</summary>
    public static string Read()
    {
        using var stream = typeof(ThirdPartyNotices).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(ResourceName + " isn't in this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
