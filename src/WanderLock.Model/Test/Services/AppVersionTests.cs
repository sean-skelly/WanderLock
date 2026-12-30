namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="AppVersion"/>: a version as in a release's tag or in the app itself, and which of two is older.
/// </summary>
public sealed class AppVersionTests
{
    [Theory]
    [InlineData("1.3.0", "1.3.0", true)]
    [InlineData("v1.3.0", "1.3.0", true)]
    [InlineData(" V1.3 ", "1.3.0", true)]
    [InlineData("v2", "2.0.0", true)]
    [InlineData("1.3.0+abc123", "1.3.0", true)] // the commit it was built from
    [InlineData("0.1.0-beta.2", "0.1.0", false)]
    [InlineData("0.1.0-beta.2+abc123", "0.1.0", false)]
    [InlineData("1.3beta", "1.3.0", false)]
    [InlineData("v1.2.0-rc1", "1.2.0", false)]
    public void TryParse_ReadsTheNumber_AndWhetherItIsFinal(string text, string number, bool isFinal)
    {
        Assert.True(AppVersion.TryParse(text, out var version));

        Assert.Equal(Version.Parse(number), version.Number);
        Assert.Equal(isFinal, version.IsFinal);
    }

    [Theory]
    [InlineData("nightly")]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("-beta.2")]
    [InlineData("99999999999.0.0")] // more than a version number can hold
    public void TryParse_WithoutANumber_Fails(string text)
    {
        Assert.False(AppVersion.TryParse(text, out _));
    }

    [Theory]
    [InlineData("1.2.9", "1.3.0", true)]
    [InlineData("1.9.0", "1.10.0", true)]
    [InlineData("1.3.0", "1.3.0", false)]
    [InlineData("1.3.0", "1.2.9", false)]
    [InlineData("0.1.0-beta.2", "0.1.0", true)] // UPD-11: a beta is older than the final release with its number
    [InlineData("0.1.0", "0.1.0-beta.2", false)]
    [InlineData("0.1.0-beta.1", "0.1.0-beta.2", false)] // betas of one number aren't told apart: none is ever offered
    [InlineData("0.1.0", "0.1.1-beta.1", true)]
    public void IsOlderThan_ComparesTheNumber_ThenABetaWithItsFinalRelease(string version, string other, bool expected)
    {
        Assert.True(AppVersion.TryParse(version, out var left));
        Assert.True(AppVersion.TryParse(other, out var right));

        Assert.Equal(expected, left.IsOlderThan(right));
    }
}
