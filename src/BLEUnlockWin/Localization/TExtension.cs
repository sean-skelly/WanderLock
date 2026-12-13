using System.Windows.Markup;

namespace BLEUnlockWin.Localization;

/// <summary>
/// UI text in XAML: <c>xmlns:loc="clr-namespace:BLEUnlockWin.Localization"</c>, then <c>Text="{loc:T status}"</c>.
/// XAML can't take constructor arguments, so the app sets <see cref="Strings"/> once at startup from the
/// container; this is the only static access to the text, and only views use it.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    /// <summary>The text for XAML; set by the app before any window is created.</summary>
    public static IStrings Strings { get; set; } = new ResourceStrings();

    public TExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Strings.T(Key);
}
