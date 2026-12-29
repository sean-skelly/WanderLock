namespace BLEUnlock.Test.Services;

/// <summary>Open Logs in the About window.</summary>
public sealed class LogFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly Mock<IUrlOpener> _opener = new();

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Open_MakesTheFolderFirst_SoThereIsSomethingToOpen()
    {
        var path = Path.Combine(_root, "logs");
        _opener.Setup(o => o.Open(path)).Callback(() => Assert.True(Directory.Exists(path)));

        new LogFolder(path, _opener.Object).Open();

        _opener.Verify(o => o.Open(path), Times.Once);
    }

    [Fact]
    public void AFolderThatCannotBeMade_IsNotOpened()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "logs");
        File.WriteAllText(path, "a file where the folder should be");

        new LogFolder(path, _opener.Object).Open();

        _opener.VerifyNoOtherCalls();
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new LogFolder(null!, _opener.Object));
        Assert.Throws<ArgumentNullException>(() => new LogFolder(_root, null!));
    }
}
