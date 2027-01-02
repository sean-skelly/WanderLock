namespace WanderLock.Wpf.Test;

/// <summary>
/// Startup settings in App.xaml.cs that can't run in a test (they need the WPF application), checked in its source.
/// </summary>
public class AppStartupTests
{
    private static string AppSource => File.ReadAllText(Path.Combine(TestPaths.AppSource, "App.xaml.cs"));

    [Fact]
    public void TheTrayMenu_FollowsWindowsLightOrDarkMode()
    {
        // WinForms draws its menus light unless told otherwise; System follows Windows' app mode. Grey entries use
        // SystemColors.GrayText, which this switches too (4.5:1 contrast on the dark menu, 5.1:1 on the light).
        var source = AppSource;
        var visualStyles = source.IndexOf("Application.EnableVisualStyles()", StringComparison.Ordinal);
        var colorMode = source.IndexOf("Application.SetColorMode(System.Windows.Forms.SystemColorMode.System)", StringComparison.Ordinal);

        Assert.True(colorMode > visualStyles && visualStyles >= 0, "SetColorMode(System) should follow EnableVisualStyles in OnStartup");
    }

    [Fact]
    public void TheWindows_AreDrawnWithoutTheGraphicsCard()
    {
        // Set before anything else: the elevated copy for Set Password shows a window too, and then ends.
        var source = AppSource;
        var softwareOnly = source.IndexOf("RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;", StringComparison.Ordinal);
        var firstWindow = source.IndexOf("UnlockSupportCommand.Run(", StringComparison.Ordinal);

        Assert.True(softwareOnly >= 0 && softwareOnly < firstWindow, "OnStartup should choose SoftwareOnly before it can show a window");
    }
}
