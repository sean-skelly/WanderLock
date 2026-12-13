using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace BLEUnlockWin.CredentialProvider.Interop;

// Written by hand from the Windows SDK's um/credentialprovider.h (10.0.26100.0): GUIDs and method order
// must match the header exactly, since COM calls go through the vtable by position. BOOL is int; strings
// returned to LogonUI are CoTaskMemAlloc'd UTF-16 (nint); HRESULTs are returned as int ([PreserveSig]).

internal enum CredentialProviderUsageScenario
{
    Invalid = 0,
    Logon = 1,
    UnlockWorkstation = 2,
    ChangePassword = 3,
    CredUI = 4,
    Plap = 5,
}

internal enum CredentialProviderFieldType
{
    Invalid = 0,
    LargeText = 1,
    SmallText = 2,
    CommandLink = 3,
    EditText = 4,
    PasswordText = 5,
    TileImage = 6,
    Checkbox = 7,
    ComboBox = 8,
    SubmitButton = 9,
}

internal enum CredentialProviderFieldState
{
    Hidden = 0,
    DisplayInSelectedTile = 1,
    DisplayInDeselectedTile = 2,
    DisplayInBoth = 3,
}

internal enum CredentialProviderFieldInteractiveState
{
    None = 0,
    ReadOnly = 1,
    Disabled = 2,
    Focused = 3,
}

internal enum CredentialProviderGetSerializationResponse
{
    NoCredentialNotFinished = 0,
    NoCredentialFinished = 1,
    ReturnCredentialFinished = 2,
    ReturnNoCredentialFinished = 3,
}

internal enum CredentialProviderStatusIcon
{
    None = 0,
    Error = 1,
    Warning = 2,
    Success = 3,
}

/// <summary>CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR; the label is a CoTaskMemAlloc'd string.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CredentialProviderFieldDescriptor
{
    public uint FieldId;
    public CredentialProviderFieldType Type;
    public nint Label;
    public Guid FieldTypeGuid;
}

/// <summary>CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION; the bytes are CoTaskMemAlloc'd.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CredentialProviderCredentialSerialization
{
    public uint AuthenticationPackage;
    public Guid CredentialProvider;
    public uint SerializationSize;
    public nint Serialization;
}

/// <summary>PROPERTYKEY.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    /// <summary>PKEY_Identity_QualifiedUserName (propkey.h): "DOMAIN\user" or "MicrosoftAccount\name@example.com".</summary>
    public static PropertyKey QualifiedUserName => new()
    {
        FormatId = new Guid(0xDA520E51, 0xF4E9, 0x4739, 0xAC, 0x82, 0x02, 0xE0, 0xA9, 0x5C, 0x90, 0x30),
        PropertyId = 100,
    };
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal unsafe partial interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, Guid* riid, nint* ppv);
    [PreserveSig] int LockServer(int lockServer);
}

[GeneratedComInterface]
[Guid("63913a93-40c1-481a-818d-4072ff8c70cc")]
internal partial interface ICredentialProviderCredential
{
    [PreserveSig] int Advise(ICredentialProviderCredentialEvents events);
    [PreserveSig] int UnAdvise();
    [PreserveSig] int SetSelected(out int autoLogon);
    [PreserveSig] int SetDeselected();
    [PreserveSig] int GetFieldState(uint fieldId, out CredentialProviderFieldState state, out CredentialProviderFieldInteractiveState interactiveState);
    [PreserveSig] int GetStringValue(uint fieldId, out nint value);
    [PreserveSig] int GetBitmapValue(uint fieldId, out nint bitmap);
    [PreserveSig] int GetCheckboxValue(uint fieldId, out int isChecked, out nint label);
    [PreserveSig] int GetSubmitButtonValue(uint fieldId, out uint adjacentTo);
    [PreserveSig] int GetComboBoxValueCount(uint fieldId, out uint itemCount, out uint selectedItem);
    [PreserveSig] int GetComboBoxValueAt(uint fieldId, uint item, out nint value);
    [PreserveSig] int SetStringValue(uint fieldId, nint value);
    [PreserveSig] int SetCheckboxValue(uint fieldId, int isChecked);
    [PreserveSig] int SetComboBoxSelectedValue(uint fieldId, uint selectedItem);
    [PreserveSig] int CommandLinkClicked(uint fieldId);
    [PreserveSig] int GetSerialization(out CredentialProviderGetSerializationResponse response,
        out CredentialProviderCredentialSerialization serialization, out nint statusText, out CredentialProviderStatusIcon statusIcon);
    [PreserveSig] int ReportResult(int status, int subStatus, out nint statusText, out CredentialProviderStatusIcon statusIcon);
}

[GeneratedComInterface]
[Guid("fd672c54-40ea-4d6e-9b49-cfb1a7507bd7")]
internal partial interface ICredentialProviderCredential2 : ICredentialProviderCredential
{
    [PreserveSig] int GetUserSid(out nint sid);
}

[GeneratedComInterface]
[Guid("fa6fa76b-66b7-4b11-95f1-86171118e816")]
internal partial interface ICredentialProviderCredentialEvents
{
    [PreserveSig] int SetFieldState(ICredentialProviderCredential credential, uint fieldId, CredentialProviderFieldState state);
    [PreserveSig] int SetFieldInteractiveState(ICredentialProviderCredential credential, uint fieldId, CredentialProviderFieldInteractiveState state);
    [PreserveSig] int SetFieldString(ICredentialProviderCredential credential, uint fieldId, nint value);
    [PreserveSig] int SetFieldCheckbox(ICredentialProviderCredential credential, uint fieldId, int isChecked, nint label);
    [PreserveSig] int SetFieldBitmap(ICredentialProviderCredential credential, uint fieldId, nint bitmap);
    [PreserveSig] int SetFieldComboBoxSelectedItem(ICredentialProviderCredential credential, uint fieldId, uint selectedItem);
    [PreserveSig] int DeleteFieldComboBoxItem(ICredentialProviderCredential credential, uint fieldId, uint item);
    [PreserveSig] int AppendFieldComboBoxItem(ICredentialProviderCredential credential, uint fieldId, nint item);
    [PreserveSig] int SetFieldSubmitButton(ICredentialProviderCredential credential, uint fieldId, uint adjacentTo);
    [PreserveSig] int OnCreatingWindow(out nint ownerWindow);
}

[GeneratedComInterface]
[Guid("d27c3481-5a1c-45b2-8aaa-c20ebbe8229e")]
internal unsafe partial interface ICredentialProvider
{
    [PreserveSig] int SetUsageScenario(CredentialProviderUsageScenario scenario, uint flags);
    [PreserveSig] int SetSerialization(CredentialProviderCredentialSerialization* serialization);
    [PreserveSig] int Advise(ICredentialProviderEvents events, nuint adviseContext);
    [PreserveSig] int UnAdvise();
    [PreserveSig] int GetFieldDescriptorCount(out uint count);
    [PreserveSig] int GetFieldDescriptorAt(uint index, CredentialProviderFieldDescriptor** descriptor);
    [PreserveSig] int GetCredentialCount(out uint count, out uint defaultIndex, out int autoLogonWithDefault);
    [PreserveSig] int GetCredentialAt(uint index, out ICredentialProviderCredential? credential);
}

[GeneratedComInterface]
[Guid("34201e5a-a787-41a3-a5a4-bd6dcf2a854e")]
internal partial interface ICredentialProviderEvents
{
    [PreserveSig] int CredentialsChanged(nuint adviseContext);
}

[GeneratedComInterface]
[Guid("13793285-3ea6-40fd-b420-15f47da41fbb")]
internal unsafe partial interface ICredentialProviderUser
{
    [PreserveSig] int GetSid(out nint sid);
    [PreserveSig] int GetProviderID(out Guid providerId);
    [PreserveSig] int GetStringValue(PropertyKey* key, out nint value);
    [PreserveSig] int GetValue(PropertyKey* key, nint propVariant);
}

[GeneratedComInterface]
[Guid("90C119AE-0F18-4520-A1F1-114366A40FE8")]
internal unsafe partial interface ICredentialProviderUserArray
{
    [PreserveSig] int SetProviderFilter(Guid* providerToFilterTo);
    [PreserveSig] int GetAccountOptions(out int options);
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out ICredentialProviderUser? user);
}

[GeneratedComInterface]
[Guid("095c1484-1c0c-4388-9c6d-500e61bf84bd")]
internal partial interface ICredentialProviderSetUserArray
{
    [PreserveSig] int SetUserArray(ICredentialProviderUserArray users);
}

/// <summary>HRESULT values used at the COM boundary.</summary>
internal static class HResults
{
    public const int S_OK = 0;
    public const int S_FALSE = 1;
    public const int E_NOTIMPL = unchecked((int)0x80004001);
    public const int E_POINTER = unchecked((int)0x80004003);
    public const int E_FAIL = unchecked((int)0x80004005);
    public const int E_INVALIDARG = unchecked((int)0x80070057);
    public const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);
    public const int CLASS_E_CLASSNOTAVAILABLE = unchecked((int)0x80040111);
}
