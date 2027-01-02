namespace WanderLock.ViewModel;

/// <summary>
/// Set Password… (macOS <c>askPassword</c>): the dialog's text, storing what the user typed, and
/// removing the stored password. The password box itself stays in the view, so the password is never a bindable
/// property.
/// </summary>
public sealed class SetPasswordViewModel(IPasswordStore store, IStrings strings)
{
    private readonly IPasswordStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));

    public string Title => _strings[Text.SetPassword];
    public string Prompt => _strings[Text.EnterPassword];
    public string Info => _strings[Text.PasswordInfo];
    public string OkText => _strings[Text.Ok];
    public string CancelText => _strings[Text.Cancel];
    public string RemoveText => _strings[Text.RemovePassword];

    /// <summary>Whether there is a stored password to remove.</summary>
    public bool CanRemove => _store.HasPassword;

    /// <summary>Why the last <see cref="Save"/> or <see cref="Remove"/> failed, or empty.</summary>
    public string Error { get; private set; } = "";

    /// <summary>The error behind <see cref="Error"/>, for the log; null if there was none, as with an empty password.</summary>
    public Exception? Failure { get; private set; }

    /// <summary>Store the password; false (with <see cref="Error"/>) if it is empty or can't be written.</summary>
    public bool Save(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            Error = _strings[Text.PasswordEmpty];
            Failure = null;
            return false;
        }

        return Try(() => _store.Save(password), Text.PasswordSaveFailed);
    }

    /// <summary>Remove this user's stored password; false (with <see cref="Error"/>) if it can't be deleted.</summary>
    public bool Remove() => Try(_store.Clear, Text.PasswordRemoveFailed);

    private bool Try(Action change, TextKey failed)
    {
        try
        {
            change();
            Error = "";
            Failure = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Error = _strings.Format(failed, ex.Message);
            Failure = ex;
            return false;
        }
    }
}
