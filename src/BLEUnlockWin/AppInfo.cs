using System.Reflection;

namespace BLEUnlockWin;

/// <summary>
/// This build's name and version, for the About window and update checks.
/// </summary>
public static class AppInfo
{
    public const string Name = "BLE Unlock Win";

    /// <summary>"major.minor.patch" from the assembly version.</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>
    /// The repository's LICENSE, shown in the About window: the MIT notice of the macOS app this ports, which
    /// must go with every copy. A test keeps it identical to the file.
    /// </summary>
    public const string License = """
        MIT License

        Copyright © 2019-2022 Takeshi Sone. MIT Licensed.
        Copyright © 2026 Skyearn. MIT Licensed.

        Permission is hereby granted, free of charge, to any person obtaining a copy
        of this software and associated documentation files (the "Software"), to deal
        in the Software without restriction, including without limitation the rights
        to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
        copies of the Software, and to permit persons to whom the Software is
        furnished to do so, subject to the following conditions:

        The above copyright notice and this permission notice shall be included in all
        copies or substantial portions of the Software.

        THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
        IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
        FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
        AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
        LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
        OUT OF OR IN CONNECTION WITH THE SOFTWARE OR OTHER DEALINGS IN THE SOFTWARE.
        """;
}
