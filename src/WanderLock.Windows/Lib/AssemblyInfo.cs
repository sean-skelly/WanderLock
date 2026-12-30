using System.Runtime.InteropServices;

// Every native DLL this library calls (user32, kernel32) is loaded from System32 only, never from the app's
// folder or the current directory. A P/Invoke into a DLL elsewhere would need its own attribute.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
