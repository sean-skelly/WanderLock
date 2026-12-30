using System.Globalization;

namespace WanderLock.Localization;

/// <summary>
/// The app's UI text in one language, looked up by key (<see cref="Text"/>), like the macOS app's <c>t("key")</c>.
/// Classes that show text take it in their constructor; the container provides <see cref="ResourceStrings"/> for
/// the Windows display language.
/// </summary>
public interface IStrings
{
    /// <summary>The language of the text, also used to format numbers in it.</summary>
    CultureInfo Culture { get; }

    /// <summary>The text for <paramref name="key"/>; the key's name if there is none.</summary>
    string this[TextKey key] { get; }

    /// <summary>The text for <paramref name="key"/> with <c>{0}</c>, <c>{1}</c>… filled in, formatted for <see cref="Culture"/>.</summary>
    string Format(TextKey key, params object?[] args);
}
