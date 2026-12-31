namespace WanderLock.Windows;

/// <summary>How the event script runs on Windows: with Windows PowerShell, without a window (DECISIONS.md 2).</summary>
public static class WindowsEventScript
{
    /// <summary>Windows PowerShell by full path: a powershell.exe next to the app or in the current folder must never run instead.</summary>
    public static readonly string PowerShellPath =
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>
    /// A script that keeps a list of the events. The user guide shows the same one. It must not contain the end of a
    /// PowerShell comment block, because <see cref="NewFile"/> puts it in one.
    /// </summary>
    public const string Example = """
        $list = "$PSScriptRoot\events.txt"
        $time = Get-Date -Format s

        switch ($args[0]) {
            'away'              { Add-Content $list "$time Walked away with $($args[2])" }
            'lost'              { Add-Content $list "$time Lost the signal of $($args[2])" }
            'back'              { Add-Content $list "$time Came back with $($args[2])" }
            'unlocked'          { Add-Content $list "$time The app unlocked the PC with $($args[2])" }
            'unlocked-manually' { Add-Content $list "$time Someone unlocked the PC by hand" }
        }
        """;

    /// <summary>
    /// What a new script starts as: comments, and the <see cref="Example"/> commented out, so that it does nothing until
    /// the user changes it. Only in English, like the names in it.
    /// </summary>
    public const string NewFile = $"""
        # WanderLock runs this file each time one of these events happens. This one file handles them all.
        #
        #   away               You walked away, and the app locked the PC or turned off the display
        #   lost               The same, because the signal was lost
        #   back               Your device is close again after away or lost. The PC may still be locked
        #   unlocked           The app unlocked the PC
        #   unlocked-manually  Someone unlocked the PC by hand while "Unlock the PC" was on. That can be you
        #
        # $args[0] is the event, and $args[2] is the name of the device. The user guide has the rest:
        # https://github.com/sean-skelly/WanderLock/blob/main/docs/USER_GUIDE.md#run-your-own-script
        #
        # The example below writes each event to events.txt, in the same folder as this file. It is switched off.
        # To try it, delete the line with <# and the line with #>, save the file, walk away, and come back.

        <#
        {Example}
        #>

        """;

    public static EventScriptCommand CommandFor(string scriptPath) => new(scriptPath, PowerShellPath,
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", scriptPath]);
}
