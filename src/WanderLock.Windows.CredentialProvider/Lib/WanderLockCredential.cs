using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WanderLock.Windows.CredentialProvider.Interop;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// The one credential the provider offers after an accepted request: a tile with a label, belonging to the
/// locked user, whose serialization is the packed unlock logon. The password is used once and cleared.
/// Every method fails closed.
/// </summary>
[GeneratedComClass]
internal sealed partial class WanderLockCredential(WanderLockCredentialProvider provider) : ICredentialProviderCredential2
{
    private readonly WanderLockCredentialProvider _provider = provider;

    public int Advise(ICredentialProviderCredentialEvents events) => HResults.S_OK;

    public int UnAdvise() => HResults.S_OK;

    public int SetSelected(out int autoLogon)
    {
        autoLogon = 1;
        return HResults.S_OK;
    }

    public int SetDeselected() => HResults.S_OK;

    public int GetFieldState(uint fieldId, out CredentialProviderFieldState state, out CredentialProviderFieldInteractiveState interactiveState)
    {
        state = fieldId == 0 ? CredentialProviderFieldState.DisplayInBoth : CredentialProviderFieldState.Hidden;
        interactiveState = CredentialProviderFieldInteractiveState.None;
        return fieldId == 0 ? HResults.S_OK : HResults.E_INVALIDARG;
    }

    public int GetStringValue(uint fieldId, out nint value)
    {
        value = 0;
        if (fieldId != 0)
            return HResults.E_INVALIDARG;
        value = Marshal.StringToCoTaskMemUni(WanderLockCredentialProvider.Label);
        return HResults.S_OK;
    }

    public int GetBitmapValue(uint fieldId, out nint bitmap)
    {
        bitmap = 0;
        return HResults.E_NOTIMPL;
    }

    public int GetCheckboxValue(uint fieldId, out int isChecked, out nint label)
    {
        isChecked = 0;
        label = 0;
        return HResults.E_NOTIMPL;
    }

    public int GetSubmitButtonValue(uint fieldId, out uint adjacentTo)
    {
        adjacentTo = 0;
        return HResults.E_NOTIMPL;
    }

    public int GetComboBoxValueCount(uint fieldId, out uint itemCount, out uint selectedItem)
    {
        itemCount = 0;
        selectedItem = 0;
        return HResults.E_NOTIMPL;
    }

    public int GetComboBoxValueAt(uint fieldId, uint item, out nint value)
    {
        value = 0;
        return HResults.E_NOTIMPL;
    }

    public int SetStringValue(uint fieldId, nint value) => HResults.E_NOTIMPL;

    public int SetCheckboxValue(uint fieldId, int isChecked) => HResults.E_NOTIMPL;

    public int SetComboBoxSelectedValue(uint fieldId, uint selectedItem) => HResults.E_NOTIMPL;

    public int CommandLinkClicked(uint fieldId) => HResults.E_NOTIMPL;

    public int GetSerialization(out CredentialProviderGetSerializationResponse response,
        out CredentialProviderCredentialSerialization serialization, out nint statusText, out CredentialProviderStatusIcon statusIcon)
    {
        response = CredentialProviderGetSerializationResponse.NoCredentialFinished;
        serialization = default;
        statusText = 0;
        statusIcon = CredentialProviderStatusIcon.None;

        char[]? password = null;
        byte[]? packed = null;
        try
        {
            password = _provider.TakePassword();
            if (password is null || _provider.User is not { } user)
                return HResults.S_OK; // nothing to sign in with: LogonUI shows the other tiles

            // Everything that can fail comes before the unmanaged copy, which LogonUI frees: a failure after it would
            // leave the packed password behind in LogonUI's memory.
            var package = _provider.AuthenticationPackage();
            packed = KerbUnlockLogon.Pack(_provider.LogonType, user.Domain, user.Name, password);
            serialization = new CredentialProviderCredentialSerialization
            {
                AuthenticationPackage = package,
                CredentialProvider = Exports.ProviderClsid,
                SerializationSize = (uint)packed.Length,
                Serialization = CopyForLogonUI(packed),
            };
            response = CredentialProviderGetSerializationResponse.ReturnCredentialFinished;
            return HResults.S_OK;
        }
        catch
        {
            return HResults.S_OK; // nothing was handed over: no credential
        }
        finally
        {
            if (password is not null)
                Array.Clear(password);
            if (packed is not null)
                Array.Clear(packed);
        }
    }

    private static nint CopyForLogonUI(byte[] packed)
    {
        var memory = Marshal.AllocCoTaskMem(packed.Length);
        Marshal.Copy(packed, 0, memory, packed.Length);
        return memory;
    }

    public int ReportResult(int status, int subStatus, out nint statusText, out CredentialProviderStatusIcon statusIcon)
    {
        statusText = 0;
        statusIcon = CredentialProviderStatusIcon.None;
        try
        {
            if (status != 0)
                _provider.SignInFailed(status, subStatus); // e.g. the stored password is out of date
        }
        catch
        {
            // Reporting must not fail LogonUI.
        }
        return HResults.S_OK;
    }

    public int GetUserSid(out nint sid)
    {
        sid = 0;
        try
        {
            if (_provider.User is not { } user)
                return HResults.E_FAIL;
            sid = Marshal.StringToCoTaskMemUni(user.Sid);
            return HResults.S_OK;
        }
        catch
        {
            return HResults.E_FAIL;
        }
    }
}
