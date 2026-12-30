namespace WanderLock.Localization;

/// <summary>
/// Why Bluetooth stopped, for the tray menu. The scanner reports Windows' <c>BluetoothError</c>
/// code names (or an exception's message); the common ones become translatable sentences, anything else is
/// shown as it came after "Bluetooth unavailable:".
/// </summary>
public static class BluetoothErrorText
{
    public static string DescribeBluetoothError(this IStrings strings, string error)
    {
        ArgumentNullException.ThrowIfNull(strings);
#pragma warning disable IDE0055 // aligned by hand
        return error switch
        {
            "RadioNotAvailable"                       => strings[Text.BluetoothErrorRadioNotAvailable],
            "DisabledByUser"                          => strings[Text.BluetoothErrorDisabledByUser],
            "DisabledByPolicy"                        => strings[Text.BluetoothErrorDisabledByPolicy],
            "NotSupported" or "TransportNotSupported" => strings[Text.BluetoothErrorNotSupported],
            "ResourceInUse"                           => strings[Text.BluetoothErrorInUse],
            _                                         => strings.Format(Text.BluetoothUnavailable, error),
        };
#pragma warning restore IDE0055
    }
}
