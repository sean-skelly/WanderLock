using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using BLEUnlockWin.Icons;
using BLEUnlockWin.ViewModel;

namespace BLEUnlockWin;

/// <summary>
/// The About window. All text and actions come from <see cref="AboutViewModel"/>; this class only shows the
/// app icon and closes on OK or Escape.
/// </summary>
public partial class AboutWindow : Window
{
    public AboutWindow(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        AppImage.Source = AppIconImage(128); // twice the shown size: sharp up to 200% display scaling
    }

    private static BitmapSource AppIconImage(int size)
    {
        using var bitmap = AppIcons.RenderApp(size);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(AppIcons.ToPng(bitmap));
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
