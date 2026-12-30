namespace WanderLock.Services;

/// <summary>
/// What the log calls a device: "device 1", "device 2", in the order they are first mentioned, until the app ends. A
/// name or address would tell others whose it is.
/// </summary>
/// <remarks>Not thread-safe: for the automation thread only.</remarks>
public sealed class DeviceNumbers
{
    private readonly Dictionary<Guid, int> _numbers = [];

    public string Of(Guid? device)
    {
        if (device is not { } id)
            return "no device";
        if (!_numbers.TryGetValue(id, out var number))
            _numbers[id] = number = _numbers.Count + 1;
        return FormattableString.Invariant($"device {number}");
    }
}
