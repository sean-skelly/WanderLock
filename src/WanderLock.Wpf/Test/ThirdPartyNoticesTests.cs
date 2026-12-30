using System.Xml.Linq;

namespace WanderLock.Wpf.Test;

/// <summary>
/// The licenses of the work of others inside the exe. They have to go along with it, and most people only
/// download the exe, so it carries the repository's THIRD-PARTY-NOTICES.txt.
/// </summary>
public class ThirdPartyNoticesTests
{
    [Fact]
    public void Text_IsTheRepositorysFile()
    {
        var file = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "THIRD-PARTY-NOTICES.txt"));

        Assert.Equal(file.ReplaceLineEndings("\n"), ThirdPartyNotices.Read().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Text_NamesEveryPackageOfTheApp_WithItsVersion()
    {
        var packages = Directory.EnumerateDirectories(TestPaths.Source)
            .Select(project => Path.Combine(project, "Lib"))
            .Where(Directory.Exists)
            .SelectMany(lib => Directory.EnumerateFiles(lib, "*.csproj"))
            .SelectMany(project => XDocument.Load(project).Descendants("PackageReference"))
            .Select(package => $"{package.Attribute("Include")?.Value} {package.Attribute("Version")?.Value}")
            .ToList();

        var text = ThirdPartyNotices.Read();

        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.Contains(package, text));
    }

    [Fact]
    public void Text_IsForThisVersionOfDotNet()
    {
        Assert.Contains($"1. .NET {Environment.Version.Major} ", ThirdPartyNotices.Read());
    }

    [Theory]
    [InlineData("Copyright (c) .NET Foundation and Contributors")]
    [InlineData("https://dotnet.microsoft.com/dotnet_library_license.htm")]
    [InlineData("https://learn.microsoft.com/legal/windows-sdk/license")]
    [InlineData("Material Design Icons")]
    [InlineData("TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION")]
    [InlineData("Copyright (c) 2022 emiyl")]
    public void Text_HasTheTermsOfEveryPart(string expected)
    {
        Assert.Contains(expected, ThirdPartyNotices.Read());
    }
}
