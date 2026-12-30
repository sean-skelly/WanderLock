namespace WanderLock.Windows.Test;

/// <summary>
/// The sign-in plug-in's own version (SemVer), and which versions of it the app works with.
/// </summary>
public class PlugInVersionTests
{
    [Theory]
    [InlineData("2.1.0", true)]
    [InlineData("2.1.7", true)]
    [InlineData("2.9.0", true)]   // only adds things
    [InlineData("2.0.9", false)]  // lacks what 2.1 added and this app uses
    [InlineData("1.9.0", false)]
    [InlineData("3.0.0", false)]  // no longer understands this app
    [InlineData("3.1.0", false)]
    public void AnAppThatNeeds21_WorksWithTheSameMajorVersion_FromThatMinorVersionUp(string installed, bool expected)
    {
        Assert.Equal(expected, PlugInVersion.Works(Version.Parse(installed), required: new Version(2, 1)));
    }

    [Fact]
    public void ThePlugInThisAppCarries_WorksWithIt()
    {
        // Raising the required version but not the plug-in's own would leave nobody able to unlock.
        Assert.True(PlugInVersion.Works(PlugInVersion.Carried, PlugInVersion.Required),
            $"carries {PlugInVersion.Carried}, needs {PlugInVersion.Required}");
    }

    [Fact]
    public void AFilesVersion_IsReadFromTheFile()
    {
        Assert.Equal(PlugInVersion.Carried, PlugInVersion.Of(typeof(CredentialProvider.Exports).Assembly.Location));
    }

    [Fact]
    public void AFileWithoutAVersion_IsZero()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.Equal(new Version(0, 0, 0), PlugInVersion.Of(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
