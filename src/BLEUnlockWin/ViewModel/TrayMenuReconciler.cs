namespace BLEUnlockWin.ViewModel;

/// <summary>
/// Decides how an open tray menu changes on a live update, like the macOS menu's in-place updates:
/// entries already on screen keep their relative order (nothing moves under the mouse, even when devices
/// re-sort by signal strength), entries no longer wanted go, and new ones are inserted. The next time the
/// menu opens it is rebuilt in the view model's own order.
/// </summary>
public static class TrayMenuReconciler
{
    /// <summary>
    /// The desired entries, arranged in the order to show them.
    /// </summary>
    /// <param name="shownKeys">Keys of the entries on screen, in screen order.</param>
    /// <param name="desired">The fresh menu level from <see cref="TrayMenuViewModel.BuildMenu"/>.</param>
    /// <exception cref="ArgumentException">Two desired entries share a key.</exception>
    public static IReadOnlyList<TrayMenuItem> Order(IReadOnlyList<string> shownKeys, IReadOnlyList<TrayMenuItem> desired)
    {
        var byKey = desired.ToDictionary(item => item.Key);

        var result = shownKeys.Where(byKey.ContainsKey).Select(key => byKey[key]).ToList();
        var placed = result.Select(item => item.Key).ToHashSet();

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            if (!placed.Add(item.Key))
                continue;

            result.Insert(InsertionIndex(result, desired, index), item);
        }

        return result;
    }

    private static int InsertionIndex(List<TrayMenuItem> result, IReadOnlyList<TrayMenuItem> desired, int index)
    {
        // New devices go after the devices already shown.
        if (desired[index].IsListEntry)
        {
            var lastListEntry = result.FindLastIndex(item => item.IsListEntry);
            if (lastListEntry >= 0)
                return lastListEntry + 1;
        }

        // Anything else goes after its nearest preceding sibling that is already placed.
        for (var previous = index - 1; previous >= 0; previous--)
        {
            var position = result.FindIndex(item => item.Key == desired[previous].Key);
            if (position >= 0)
                return position + 1;
        }
        return 0;
    }
}
