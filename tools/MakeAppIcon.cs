// Writes src/WanderLock.Wpf/Lib/Assets/WanderLock.ico, the .exe's icon, from the same drawing code the app uses
// for its tray and window icons (WanderLock.Wpf.View.AppIcons, after the macOS app's icons/*.svg).
// Like the macOS app's icons/mkicons; run again after changing the drawing:
//
//     dotnet run tools/MakeAppIcon.cs
//
#:project ../src/WanderLock.Wpf/Lib/WanderLock.Wpf.csproj
#:property TargetFramework=net11.0-windows10.0.19041.0
#:property UseWPF=true
#:property UseWindowsForms=true
#:property PublishAot=false

using System.IO;
using WanderLock.Wpf.View;

var path = args.Length > 0
    ? args[0]
    : Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", "..", "src", "WanderLock.Wpf", "Lib", "Assets", "WanderLock.ico");
path = Path.GetFullPath(path);
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
using (var file = File.Create(path))
    AppIcons.WriteIco(file, AppIcons.IcoSizes);
Console.WriteLine($"Wrote {path} ({string.Join(", ", AppIcons.IcoSizes)} px)");
