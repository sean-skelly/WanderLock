using System.IO;
using BLEUnlockWin.Localization;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// Set Password… (macOS <c>askPassword</c>): the dialog's text, and storing what the user typed. The
/// password box itself stays in the view, so the password is never a bindable property.
/// </summary>
public sealed class SetPasswordViewModel
{
    private readonly IPasswordStore _store;
    private readonly IStrings _strings;

    public SetPasswordViewModel(IPasswordStore store, IStrings strings)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    }

    public string Title => _strings.T("set_password");
    public string Prompt => _strings.T("enter_password");
    public string Info => _strings.T("password_info");
    public string OkText => _strings.T("ok");
    public string CancelText => _strings.T("cancel");

    /// <summary>Why the last <see cref="Save"/> failed, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Store the password; false (with <see cref="Error"/>) if it is empty or can't be written.</summary>
    public bool Save(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            Error = _strings.T("password_empty");
            return false;
        }

        try
        {
            _store.Save(password);
            Error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Error = _strings.T("password_save_failed", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The macOS launch check: ask for the password when unlocking is on, would type it (not Wake without
    /// Unlocking) and none is stored. Here also only once the sign-in plug-in is installed, since nothing
    /// else could use it.
    /// </summary>
    public static bool ShouldAskAtLaunch(Settings settings, IPasswordStore store, bool unlockAvailable)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(store);
        return unlockAvailable && settings.UnlockEnabled && !settings.WakeWithoutUnlocking && !store.HasPassword;
    }
}
