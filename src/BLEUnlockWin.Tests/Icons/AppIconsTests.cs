using System.Drawing;
using System.IO;
using BLEUnlockWin.Icons;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.Icons;

/// <summary>
/// The padlock icons drawn from the macOS app's SVG artwork (icons/unlock.svg, unlock-outline.svg,
/// unlock-with-circle.svg). Pixels are checked at points of the 24×24 SVG canvas.
/// </summary>
public class AppIconsTests
{
    private const int Size = 48; // 2 pixels per SVG unit

    private static Color At(Bitmap bitmap, double x, double y) =>
        bitmap.GetPixel((int)(x * bitmap.Width / 24.0), (int)(y * bitmap.Height / 24.0));

    [Theory]
    [InlineData(TrayIconState.Present, PadlockGlyph.Filled, 1.0)]
    [InlineData(TrayIconState.Away, PadlockGlyph.Outline, 1.0)]
    [InlineData(TrayIconState.Idle, PadlockGlyph.Outline, 1.0)]
    [InlineData(TrayIconState.Paused, PadlockGlyph.Outline, 0.5)]
    public void TrayStyle_FollowsTheMac_FilledWhileTheDeviceIsPresent(TrayIconState state, PadlockGlyph glyph, double opacity)
    {
        var style = TrayIconStyle.For(state);

        Assert.Equal(glyph, style.Glyph);
        Assert.Equal(opacity, style.Opacity);
    }

    [Fact]
    public void FilledGlyph_FillsTheBody_AndLeavesTheKeyholeOpen()
    {
        using var bitmap = AppIcons.RenderGlyph(PadlockGlyph.Filled, Size, Color.Black);

        Assert.Equal(new Size(Size, Size), bitmap.Size);
        Assert.Equal(255, At(bitmap, 7, 19).A);  // body
        Assert.Equal(0, At(bitmap, 12, 15).A);   // keyhole
        Assert.Equal(0, At(bitmap, 1.5, 1.5).A); // outside
    }

    [Fact]
    public void OutlineGlyph_DrawsTheEdge_AndLeavesTheBodyOpen()
    {
        using var bitmap = AppIcons.RenderGlyph(PadlockGlyph.Outline, Size, Color.Black);

        Assert.Equal(255, At(bitmap, 5, 15).A);  // left edge, between x 4 and 6
        Assert.Equal(0, At(bitmap, 7.5, 18.5).A); // inside the body
        Assert.Equal(255, At(bitmap, 12, 15).A); // keyhole dot
    }

    [Theory]
    [InlineData(false, 255)] // dark taskbar: white glyph
    [InlineData(true, 0)]    // light taskbar: black glyph
    public void TrayIcon_MatchesTheTaskbarTheme(bool lightTaskbar, int channel)
    {
        using var bitmap = AppIcons.RenderTray(TrayIconState.Present, Size, lightTaskbar);

        var body = At(bitmap, 7, 19);
        Assert.Equal(255, body.A);
        Assert.Equal(channel, body.R);
        Assert.Equal(channel, body.G);
        Assert.Equal(channel, body.B);
    }

    [Fact]
    public void TrayIcon_Paused_IsHalfTransparent()
    {
        using var bitmap = AppIcons.RenderTray(TrayIconState.Paused, Size, lightTaskbar: false);

        Assert.InRange(At(bitmap, 5, 15).A, 120, 135);
    }

    [Fact]
    public void AppIcon_IsAWhitePadlockOnADarkCircle()
    {
        using var bitmap = AppIcons.RenderApp(Size);

        Assert.Equal(0, At(bitmap, 0.3, 0.3).A); // corner, outside the circle
        Assert.Equal(Color.FromArgb(255, 0x33, 0x33, 0x33), At(bitmap, 2, 12)); // circle, left of the padlock
        // The padlock is scaled by 0.7 and moved by (5.25, 4.5): its body point (7, 19) lands at (8.6, 16.45).
        Assert.Equal(Color.FromArgb(255, 255, 255, 255), At(bitmap, 8.6, 16.45));
    }

    [Fact]
    public void WriteIco_HoldsOnePngPerSize()
    {
        int[] sizes = [16, 32, 256];
        using var stream = new MemoryStream();

        AppIcons.WriteIco(stream, sizes);

        var bytes = stream.ToArray();
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0)); // reserved
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2)); // icon
        Assert.Equal(sizes.Length, BitConverter.ToUInt16(bytes, 4));
        for (var i = 0; i < sizes.Length; i++)
        {
            var entry = 6 + 16 * i;
            Assert.Equal(sizes[i] % 256, bytes[entry]);     // width, 0 meaning 256
            Assert.Equal(sizes[i] % 256, bytes[entry + 1]); // height
            Assert.Equal(32, BitConverter.ToUInt16(bytes, entry + 6)); // bits per pixel
            var length = BitConverter.ToInt32(bytes, entry + 8);
            var offset = BitConverter.ToInt32(bytes, entry + 12);
            Assert.True(offset + length <= bytes.Length);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, bytes[offset..(offset + 4)]);
            using var png = new Bitmap(new MemoryStream(bytes, offset, length));
            Assert.Equal(new Size(sizes[i], sizes[i]), png.Size);
        }
    }

    [Fact]
    public void TheAppsIconFile_HasTheStandardSizes()
    {
        var path = Path.Combine(TestPaths.AppSource, "Assets", "BLEUnlockWin.ico");
        var bytes = File.ReadAllBytes(path);

        var count = BitConverter.ToUInt16(bytes, 4);
        var sizes = Enumerable.Range(0, count).Select(i => bytes[6 + 16 * i] == 0 ? 256 : bytes[6 + 16 * i]);
        Assert.Equal(AppIcons.IcoSizes, sizes);
    }

    [Fact]
    public void SavePng_WritesTheAppIcon()
    {
        var path = Path.Combine(Path.GetTempPath(), $"BLEUnlockWin.Tests.{Guid.NewGuid():N}", "icon.png");
        try
        {
            AppIcons.SavePng(path, 64);

            using var png = new Bitmap(path);
            Assert.Equal(new Size(64, 64), png.Size);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    [InlineData("1", false)]
    public void TaskbarTheme_ComesFromTheRegistryValue(object? value, bool light)
    {
        Assert.Equal(light, AppIcons.IsLightTaskbar(value));
    }
}
