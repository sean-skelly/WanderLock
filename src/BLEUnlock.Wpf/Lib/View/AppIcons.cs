using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using MediaGeometry = System.Windows.Media.Geometry;
using MediaPoint = System.Windows.Point;

namespace BLEUnlock.Wpf.View;

/// <summary>The macOS app's two padlock drawings.</summary>
public enum PadlockGlyph
{
    /// <summary><c>icons/unlock.svg</c>: the menu bar icon while the device is seen ("StatusBarConnected").</summary>
    Filled,
    /// <summary><c>icons/unlock-outline.svg</c>: the menu bar icon otherwise ("StatusBarDisconnected").</summary>
    Outline,
}

/// <summary>How the tray icon looks in each state.</summary>
public readonly record struct TrayIconStyle(PadlockGlyph Glyph, double Opacity)
{
    /// <summary>
    /// As on the Mac, a filled padlock while the device is close and an outline otherwise; paused (asleep or
    /// Bluetooth off) is the outline at half strength.
    /// </summary>
#pragma warning disable IDE0055 // aligned by hand
    public static TrayIconStyle For(TrayIconState state) => state switch
    {
        TrayIconState.Present => new(PadlockGlyph.Filled,  1.0),
        TrayIconState.Paused  => new(PadlockGlyph.Outline, 0.5),
        _                     => new(PadlockGlyph.Outline, 1.0),
    };
#pragma warning restore IDE0055
}

/// <summary>
/// The app's icons, drawn from the macOS app's SVG artwork (the 24×24 paths of <c>icons/*.svg</c>) at any
/// size: the tray icon in the taskbar's colour, and the app icon (a white padlock on a dark circle,
/// <c>icons/unlock-with-circle.svg</c>) for the .exe, windows and notifications.
/// </summary>
public static class AppIcons
{
    /// <summary>The sizes in <c>Assets/BLEUnlockWin.ico</c> (Windows picks one per DPI and view).</summary>
    public static readonly int[] IcoSizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

    // The SVG path data, unchanged. Nonzero filling ("F1"), as in SVG: the holes wind the other way.
    private const string FilledPath =
        "M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6C4.89,22 4,21.1 4,20V10A2,2 0 0,1 6,8H15V6A3,3 0 0,0 12,3A3,3 0 0,0 9,6H7" +
        "A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,17A2,2 0 0,0 14,15A2,2 0 0,0 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17Z";

    private const string OutlinePath =
        "M18,20V10H6V20H18M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6C4.89,22 4,21.1 4,20V10A2,2 0 0,1 6,8H15V6A3,3 0 0,0 12,3" +
        "A3,3 0 0,0 9,6H7A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,17A2,2 0 0,1 10,15A2,2 0 0,1 12,13A2,2 0 0,1 14,15A2,2 0 0,1 12,17Z";

    private static readonly Color CircleColor = Color.FromArgb(0x33, 0x33, 0x33);

    /// <summary>A padlock filling a <paramref name="size"/>-pixel square, in one colour on transparent.</summary>
    public static Bitmap RenderGlyph(PadlockGlyph glyph, int size, Color color)
    {
        var bitmap = NewBitmap(size);
        using var g = NewGraphics(bitmap);
        using var brush = new SolidBrush(color);
        using var path = ToPath(PathData(glyph), size / 24f, 0, 0);
        g.FillPath(brush, path);
        return bitmap;
    }

    /// <summary>The tray icon for <paramref name="state"/>: white on a dark taskbar, black on a light one.</summary>
    public static Bitmap RenderTray(TrayIconState state, int size, bool lightTaskbar)
    {
        var style = TrayIconStyle.For(state);
        var alpha = (int)Math.Round(255 * style.Opacity);
        var color = lightTaskbar ? Color.FromArgb(alpha, 0, 0, 0) : Color.FromArgb(alpha, 255, 255, 255);
        return RenderGlyph(style.Glyph, size, color);
    }

    /// <summary>The app icon: the filled padlock in white, scaled 0.7 and moved by (5.25, 4.5), on a dark circle.</summary>
    public static Bitmap RenderApp(int size)
    {
        var bitmap = NewBitmap(size);
        using var g = NewGraphics(bitmap);
        using (var circle = new SolidBrush(CircleColor))
            g.FillEllipse(circle, 0, 0, size, size);

        var scale = size / 24f;
        using var white = new SolidBrush(Color.White);
        using var path = ToPath(FilledPath, scale * 0.7f, 5.25f * 0.7f * scale, 4.5f * 0.7f * scale);
        g.FillPath(white, path);
        return bitmap;
    }

    /// <summary>An .ico file with the app icon at each size, stored as PNG (Windows Vista and later).</summary>
    public static void WriteIco(Stream stream, IReadOnlyList<int> sizes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(sizes);

        var images = sizes.Select(size =>
        {
            using var bitmap = RenderApp(size);
            return bitmap.ToPng();
        }).ToList();

        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0);            // reserved
        writer.Write((ushort)1);            // type: icon
        writer.Write((ushort)sizes.Count);
        var offset = 6 + 16 * sizes.Count;
        for (var i = 0; i < sizes.Count; i++)
        {
            writer.Write((byte)(sizes[i] % 256)); // width; 0 means 256
            writer.Write((byte)(sizes[i] % 256)); // height
            writer.Write((byte)0);                // palette size
            writer.Write((byte)0);                // reserved
            writer.Write((ushort)1);              // colour planes
            writer.Write((ushort)32);             // bits per pixel
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images)
            writer.Write(image);
    }

    /// <summary>Write the app icon as a PNG file, creating its folder (the notification icon needs a file).</summary>
    public static void SavePng(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var bitmap = RenderApp(size);
        File.WriteAllBytes(path, bitmap.ToPng());
    }

    /// <summary>The bitmap as PNG bytes.</summary>
    public static byte[] ToPng(this Bitmap bitmap)
    {
        using var buffer = new MemoryStream();
        bitmap.Save(buffer, ImageFormat.Png);
        return buffer.ToArray();
    }

    /// <summary>
    /// Whether the taskbar is light, from <c>HKCU\...\Themes\Personalize\SystemUsesLightTheme</c> (a DWORD,
    /// 1 for light). Anything else counts as dark, the Windows 11 default.
    /// </summary>
    public static bool IsLightTaskbar(object? registryValue) => registryValue is int value && value != 0;

    private static string PathData(PadlockGlyph glyph) => glyph == PadlockGlyph.Filled ? FilledPath : OutlinePath;

    /// <summary>
    /// The SVG path as a GDI+ path: WPF parses the SVG path syntax (arcs included) and flattens it to lines,
    /// which are scaled and moved here; nonzero filling as in SVG.
    /// </summary>
    private static GraphicsPath ToPath(string data, float scale, float dx, float dy)
    {
        var flat = MediaGeometry.Parse("F1 " + data).GetFlattenedPathGeometry(0.005, System.Windows.Media.ToleranceType.Absolute);
        var path = new GraphicsPath(FillMode.Winding);
        PointF Map(MediaPoint p) => new((float)(p.X * scale + dx), (float)(p.Y * scale + dy));

        foreach (var figure in flat.Figures)
        {
            var points = new List<PointF> { Map(figure.StartPoint) };
            foreach (var segment in figure.Segments)
            {
                switch (segment)
                {
                    case System.Windows.Media.PolyLineSegment lines:
                        points.AddRange(lines.Points.Select(Map));
                        break;
                    case System.Windows.Media.LineSegment line:
                        points.Add(Map(line.Point));
                        break;
                    default:
                        continue;
                }
            }
            if (points.Count > 2)
                path.AddPolygon(points.ToArray());
        }
        return path;
    }

    private static Bitmap NewBitmap(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        return new Bitmap(size, size, PixelFormat.Format32bppArgb);
    }

    private static Graphics NewGraphics(Bitmap bitmap)
    {
        var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        return g;
    }
}
