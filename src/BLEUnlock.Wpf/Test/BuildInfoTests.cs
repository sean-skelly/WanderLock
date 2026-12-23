namespace BLEUnlock.Wpf.Test;

/// <summary>
/// The app's version comes from publishing (<c>dotnet publish -p:Version=1.3.0</c>, from the release tag). A build
/// that wasn't given one, such as this test's, is 0.0.0, so it never passes for a release.
/// </summary>
public class BuildInfoTests
{
    [Fact]
    public void ABuildWithoutAVersion_IsZero()
    {
        Assert.Equal("0.0.0", BuildInfo.Version);
    }

    [Fact]
    public void ABuildWithoutAVersion_IsOfferedEveryRelease()
    {
        Assert.True(UpdateChecker.IsNewer("v1.0.0", BuildInfo.Version));
    }

    [Fact]
    public void TheBundledPlugIn_IsPublishedWithTheAppsVersion()
    {
        // The plug-in is published by a separate dotnet publish inside the app's build (BundleUnlockSupport), which
        // doesn't see the app's -p:Version unless it is passed on: the installed DLL should say which release it came from.
        var project = File.ReadAllText(Path.Combine(TestPaths.AppSource, "BLEUnlock.Wpf.csproj"));
        var publish = project[project.IndexOf("<Exec Command=\"dotnet publish", StringComparison.Ordinal)..];
        publish = publish[..publish.IndexOf("/>", StringComparison.Ordinal)];

        Assert.Contains("-p:Version=$(Version)", publish);
    }
}
