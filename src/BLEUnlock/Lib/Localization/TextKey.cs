namespace BLEUnlock.Localization;

/// <summary>
/// The key of one UI text, for <see cref="IStrings"/>: <c>strings[Text.LockNow]</c>. The keys are listed in
/// <see cref="Text"/>; a separate type, so a plain string can't be passed by mistake.
/// </summary>
/// <param name="Name">The text's key in <c>Strings.resx</c>, the macOS app's key (for example <c>lock_now</c>).</param>
public readonly record struct TextKey(string Name);
