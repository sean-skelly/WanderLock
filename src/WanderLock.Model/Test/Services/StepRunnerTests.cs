namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="StepRunner"/> keeps a step that fails from stopping the ones after it, and doesn't fill the log with it.
/// </summary>
public class StepRunnerTests
{
    private readonly List<string> _lines = [];
    private readonly StepRunner _steps;

    public StepRunnerTests()
    {
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(LogDetail.Normal, It.IsAny<string>())).Callback((LogDetail _, string line) => _lines.Add(line));
        _steps = new StepRunner(log.Object);
    }

    [Fact]
    public void AStep_Runs_AndNothingIsLogged()
    {
        var runs = 0;

        _steps.Run("Counting", () => runs++);

        Assert.Equal(1, runs);
        Assert.Empty(_lines);
    }

    [Fact]
    public void AStepThatFails_IsLogged_WithItsNameAndError()
    {
        _steps.Run("Updating the icon", () => throw new InvalidOperationException("No icon."));

        var line = Assert.Single(_lines);
        Assert.StartsWith("Updating the icon failed", line);
        Assert.Contains("No icon.", line);
    }

    [Fact]
    public void AStepThatKeepsFailing_IsLoggedOnce()
    {
        for (var i = 0; i < 10; i++)
            _steps.Run("Updating the icon", () => throw new InvalidOperationException($"No icon {i}."));

        Assert.Single(_lines);
    }

    [Fact]
    public void AStepThatFailsNowAndThen_IsLoggedOnce()
    {
        for (var i = 0; i < 10; i++)
        {
            _steps.Run("Updating the icon", () => throw new InvalidOperationException("No icon."));
            _steps.Run("Updating the icon", () => { });
        }

        Assert.Single(_lines);
    }

    [Fact]
    public void AnotherError_OrAnotherStep_IsLoggedToo()
    {
        _steps.Run("Updating the icon", () => throw new InvalidOperationException("No icon."));
        _steps.Run("Updating the icon", () => throw new ArgumentException("Wrong size."));
        _steps.Run("Updating the status", () => throw new InvalidOperationException("No text."));

        Assert.Equal(3, _lines.Count);
    }

    [Fact]
    public void Constructor_RejectsAMissingLog() => Assert.Throws<ArgumentNullException>(() => new StepRunner(null!));
}
