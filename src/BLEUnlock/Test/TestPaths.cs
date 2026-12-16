namespace BLEUnlock.Test;

/// <summary>The repository, found above the test output folder, for tests that check files in the source tree.</summary>
internal static class TestPaths
{
    public static string RepositoryRoot { get; } = Find();

    /// <summary>The source folder, <c>src</c>: one folder per project, its code in <c>Lib</c> and its tests in <c>Test</c>.</summary>
    public static string Source => Path.Combine(RepositoryRoot, "src");

    /// <summary>The model's code, <c>src/BLEUnlock/Lib</c>.</summary>
    public static string ModelSource => Path.Combine(Source, "BLEUnlock", "Lib");

    /// <summary>The WPF app's code, <c>src/BLEUnlock.Wpf/Lib</c>.</summary>
    public static string AppSource => Path.Combine(Source, "BLEUnlock.Wpf", "Lib");

    private static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "BLEUnlock", "Lib", "BLEUnlock.csproj")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Repository not found above " + AppContext.BaseDirectory);
    }
}
