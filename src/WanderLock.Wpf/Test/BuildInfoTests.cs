namespace WanderLock.Wpf.Test;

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

    [Theory]
    [InlineData("0.1.0-beta.2+15a9160", "0.1.0-beta.2")] // UPD-14
    [InlineData("0.1.0+15a9160", "0.1.0")]
    [InlineData("0.1.0", "0.1.0")]
    [InlineData("", "0.0.0")]
    public void TheVersion_IsTheOneGivenToTheBuild_WithoutTheCommit(string productVersion, string expected)
    {
        Assert.Equal(expected, BuildInfo.WithoutCommit(productVersion));
    }

    [Fact]
    public void ABuildWithoutAVersion_IsOfferedEveryRelease()
    {
        Assert.True(UpdateChecker.IsNewer("v1.0.0", BuildInfo.Version));
    }

    [Fact]
    public void TheBundledPlugIn_KeepsItsOwnVersion()
    {
        // Its version says which apps it works with (PlugInVersion), so the app's must not replace it: neither in the
        // separate dotnet publish inside the app's build (BundleUnlockSupport), nor as a referenced project.
        var project = File.ReadAllText(Path.Combine(TestPaths.AppSource, "WanderLock.Wpf.csproj"));
        var publish = project[project.IndexOf("<Exec Command=\"dotnet publish", StringComparison.Ordinal)..];
        publish = publish[..publish.IndexOf("/>", StringComparison.Ordinal)];

        Assert.DoesNotContain("-p:Version", publish);

        var plugIn = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "src", "WanderLock.Windows.CredentialProvider", "Lib",
            "WanderLock.Windows.CredentialProvider.csproj"));
        Assert.Contains("TreatAsLocalProperty=\"Version\"", plugIn);
        Assert.Contains($"<Version>{PlugInVersion.Carried}</Version>", plugIn);
    }
}
