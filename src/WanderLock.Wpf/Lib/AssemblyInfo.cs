using System.Runtime.InteropServices;
using System.Windows;

// Every native DLL the app calls (user32, kernel32) is loaded from System32 only, never from the app's folder or
// the current directory. A P/Invoke into a DLL elsewhere would need its own attribute.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]
