namespace BLEUnlockWin.ViewModel;

/// <summary>Opens a web page or settings page (<c>ms-settings:</c>) the way Windows would on a click.</summary>
public interface IUrlOpener
{
    void Open(string url);
}
