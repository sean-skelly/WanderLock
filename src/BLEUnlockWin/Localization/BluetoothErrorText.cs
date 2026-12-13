namespace BLEUnlockWin.Localization;

/// <summary>
/// Why Bluetooth stopped, for the tray and the Status Window. The scanner reports Windows' <c>BluetoothError</c>
/// code names (or an exception's message); the common ones become translatable sentences, anything else is
/// shown as it came after "Bluetooth unavailable:".
/// </summary>
public static class BluetoothErrorText
{
    public static string Describe(IStrings strings, string? error)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return error switch
        {
            "RadioNotAvailable" => strings.T("bluetooth_error_radio_not_available"),
            "DisabledByUser" => strings.T("bluetooth_error_disabled_by_user"),
            "DisabledByPolicy" => strings.T("bluetooth_error_disabled_by_policy"),
            "NotSupported" or "TransportNotSupported" => strings.T("bluetooth_error_not_supported"),
            "ResourceInUse" => strings.T("bluetooth_error_in_use"),
            _ => strings.T("bluetooth_unavailable", error ?? ""),
        };
    }
}
