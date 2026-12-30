using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace WanderLock.Wpf.View;

/// <summary>
/// The About window. All text and actions come from <see cref="AboutViewModel"/>; this class only shows the
/// app icon and closes on OK or Escape.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "A WPF window: shows AboutViewModel, which is tested, and the app icon")]
public partial class AboutWindow : Window
{
    public AboutWindow(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        AppImage.Source = AppIconImage(128); // twice the shown size: sharp up to 200% display scaling
    }

    private static BitmapImage AppIconImage(int size)
    {
        using var bitmap = AppIcons.RenderApp(size);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bitmap.ToPng());
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
