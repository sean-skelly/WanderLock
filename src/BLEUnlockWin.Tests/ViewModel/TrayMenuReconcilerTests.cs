using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// Live updates of an open tray menu: entries already on screen keep their place, so nothing moves under
/// the mouse; gone entries are removed; new ones are inserted.
/// </summary>
public class TrayMenuReconcilerTests
{
    private static TrayMenuItem Item(string key) => new(key, key: key);
    private static TrayMenuItem Device(string key) => new(key, key: key, isListEntry: true);

    private static List<string> Order(IReadOnlyList<string> shown, params TrayMenuItem[] desired) =>
        TrayMenuReconciler.Order(shown, desired).Select(i => i.Key).ToList();

    [Fact]
    public void NothingShown_GivesTheDesiredOrder()
    {
        Assert.Equal(["a", "b", "c"], Order([], Item("a"), Item("b"), Item("c")));
    }

    [Fact]
    public void ShownEntries_KeepTheirOrder_EvenWhenTheDesiredOrderChanges()
    {
        // Devices re-sorted by signal strength: on screen they stay put.
        Assert.Equal(["status", "d1", "d2", "d3"],
            Order(["status", "d1", "d2", "d3"], Item("status"), Device("d3"), Device("d1"), Device("d2")));
    }

    [Fact]
    public void EntriesNoLongerWanted_AreDropped()
    {
        Assert.Equal(["a", "c"], Order(["a", "b", "c"], Item("a"), Item("c")));
    }

    [Fact]
    public void NewListEntries_GoAfterTheLastShownListEntry()
    {
        Assert.Equal(["d1", "d2", "new", "label"],
            Order(["d1", "d2", "label"], Device("new"), Device("d1"), Device("d2"), Item("label")));
    }

    [Fact]
    public void NewOtherEntries_GoAfterTheirNearestPrecedingShownSibling()
    {
        // A "last action" line appears below the dry-run line.
        Assert.Equal(["status", "dry-run", "last-action", "lock"],
            Order(["status", "dry-run", "lock"], Item("status"), Item("dry-run"), Item("last-action"), Item("lock")));
    }

    [Fact]
    public void NewEntryWithNoShownPredecessor_GoesFirst()
    {
        Assert.Equal(["bluetooth-error", "d1"], Order(["d1"], Item("bluetooth-error"), Device("d1")));
    }

    [Fact]
    public void FirstListEntry_ReplacesAPlaceholderInPlace()
    {
        // "Scanning…" disappears when the first device arrives.
        Assert.Equal(["error", "d1"], Order(["error", "scanning"], Item("error"), Device("d1")));
    }

    [Fact]
    public void SeveralNewListEntries_KeepTheirDesiredOrderAtTheEnd()
    {
        Assert.Equal(["d1", "n1", "n2"], Order(["d1"], Device("n1"), Device("d1"), Device("n2")));
    }

    [Fact]
    public void DuplicateDesiredKeys_AreRejected()
    {
        Assert.Throws<ArgumentException>(() => Order([], Item("a"), Item("a")));
    }
}
