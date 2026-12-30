namespace WanderLock.Test;

/// <summary>The app's English text: tests assert on it whatever the Windows display language of the machine.</summary>
internal static class TestStrings
{
    public static readonly IStrings English = new ResourceStrings(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
}
