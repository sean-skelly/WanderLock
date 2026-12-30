namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="ImportantUpdateLine"/>: the line in the release notes that marks a security fix (UPD-20 to UPD-24). The
/// notes come from outside the app, so whatever else is in them must make no difference.
/// </summary>
public sealed class ImportantUpdateLineTests
{
    private const string Line = "Important if you have a version before 0.1.2.";

    [Theory]
    [InlineData(Line)]
    [InlineData("**Important if you have a version before 0.1.2.**")]
    [InlineData("**Important if you have a version before 0.1.2**.")]
    [InlineData("**Important** if you have a version before 0.1.2")]
    [InlineData("__Important if you have a version before 0.1.2.__")]
    [InlineData("  \t IMPORTANT IF YOU HAVE A VERSION BEFORE 0.1.2  ")]
    [InlineData("**Important if you have a version before 0.1.2.**\r\n\r\n- Something new")] // GitHub's line ends
    [InlineData("- Something new\n" + Line + "\n- Something else")]
    [InlineData("- Something new\r" + Line)]
    public void Read_FindsTheLine_WhateverItsTypeCapitalsSpacesAndPeriod(string notes) // UPD-23
    {
        Assert.Equal("0.1.2", ImportantUpdateLine.Read(notes));
    }

    [Theory]
    [InlineData("")]
    [InlineData("- Something new")]
    [InlineData("Importent if you have a version before 0.1.2.")] // misspelled
    [InlineData("Important if you have a version older than 0.1.2.")]
    [InlineData("Important if you have a version")]
    [InlineData("Important if you have a version beforehand")]
    [InlineData("This is important if you have a version before 0.1.2.")] // not on its own
    [InlineData("Not so: Important if you have a version before 0.1.2.")]
    [InlineData("Important if you have\na version before 0.1.2.")] // two lines
    [InlineData("Wichtig, wenn du eine Version vor 0.1.2 hast.")]
    public void Read_WithoutTheLine_IsEmpty(string notes)
    {
        Assert.Empty(ImportantUpdateLine.Read(notes));
    }

    [Theory]
    [InlineData("Important if you have a version before.")]
    [InlineData("Important if you have a version before the redesign.")]
    [InlineData("Important if you have a version before 0.1.")] // all three numbers are needed
    [InlineData("Important if you have a version before 0.1.2.3.")]
    [InlineData("Important if you have a version before v0.1.2.")]
    [InlineData("Important if you have a version before 0.1.2-beta.1.")]
    [InlineData("Important if you have a version before 0.1.2, or unlock support.")]
    [InlineData("Important if you have a version before 99999999999.0.0.")]
    [InlineData("Important if you have a version before \u0660.\u0661.\u0662.")] // digits of another script
    public void Read_WithoutAReadableNumber_MeansEveryone(string notes) // UPD-22
    {
        Assert.Equal(ImportantUpdateLine.Everyone, ImportantUpdateLine.Read(notes));
    }

    [Theory]
    [InlineData("0.1.2", "0.1.10", "0.1.10")] // as numbers, not as text
    [InlineData("0.1.10", "0.1.2", "0.1.10")]
    [InlineData("0.1.2", "soon", ImportantUpdateLine.Everyone)]
    [InlineData("soon", "0.1.2", ImportantUpdateLine.Everyone)]
    public void Read_WithSeveralLines_TakesTheOneForMostPeople(string first, string second, string expected) // UPD-22
    {
        var notes = $"Important if you have a version before {first}.\nImportant if you have a version before {second}.";

        Assert.Equal(expected, ImportantUpdateLine.Read(notes));
    }

    [Fact]
    public void Read_CopesWithNotesOfAnySize()
    {
        var notes = "Important " + new string(' ', 200_000) + "if\n" + new string('*', 200_001) + "\n" + Line;

        Assert.Equal("0.1.2", ImportantUpdateLine.Read(notes));
    }

    [Theory]
    [InlineData("0.1.2", "0.1.1", true)]
    [InlineData("0.1.2", "0.1.2", false)]
    [InlineData("0.1.2", "0.2.0", false)]
    [InlineData("0.1.2", "0.1.2-beta.1", true)] // a beta is older than the final release
    [InlineData("", "0.1.1", false)]
    [InlineData(ImportantUpdateLine.Everyone, "0.1.1", true)]
    [InlineData("damaged", "0.1.1", true)] // from the settings file: a false alarm is better
    public void AppliesTo_VersionsBeforeTheNumber(string importantBefore, string version, bool expected) // UPD-22
    {
        Assert.Equal(expected, ImportantUpdateLine.AppliesTo(importantBefore, version));
    }
}
