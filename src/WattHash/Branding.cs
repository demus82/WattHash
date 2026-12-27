using System.Drawing.Drawing2D;

namespace WattHash;

/// <summary>The app's icon and logo (spec §7.9), from the files in Resources.</summary>
internal static class Branding
{
    /// <summary>Shared by every window for the app's lifetime: never dispose it. Holds a frame for each usual size, 16 to 256 px.</summary>
    public static Icon AppIcon { get; } = LoadIcon();

    /// <summary>The logo with <paramref name="text"/> to its right, both centred on the same line. Sizes are at 96 DPI.</summary>
    public static FlowLayoutPanel WithLogo(int logoSize, Control text)
    {
        var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        text.Anchor = AnchorStyles.Left;   // neither top nor bottom: centred beside the logo
        header.Controls.AddRange([new LogoBox(logoSize) { Margin = new Padding(0, 0, 8, 0), Anchor = AnchorStyles.Left }, text]);
        return header;
    }

    /// <summary>A picture from Resources; the caller disposes it.</summary>
    public static Image LoadImage(string fileName)
    {
        using var stream = Open(fileName);
        using var image = Image.FromStream(stream);
        return new Bitmap(image);   // a copy, so the stream can close
    }

    private static Icon LoadIcon()
    {
        using var stream = Open("WattHash.ico");
        return new Icon(stream);
    }

    private static Stream Open(string fileName) =>
        typeof(Branding).Assembly.GetManifestResourceStream($"WattHash.{fileName}")
            ?? throw new InvalidOperationException($"{fileName} is missing from the build.");
}

/// <summary>The logo, scaled down smoothly from its 256 px picture; PictureBox's own scaling leaves jagged edges.</summary>
internal sealed class LogoBox : PictureBox
{
    public LogoBox(int size)
    {
        Image = Branding.LoadImage("logo.png");
        SizeMode = PictureBoxSizeMode.Zoom;
        Size = new Size(size, size);
    }

    protected override void OnPaint(PaintEventArgs pe)
    {
        pe.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        pe.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        base.OnPaint(pe);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Image?.Dispose();
        base.Dispose(disposing);
    }
}
