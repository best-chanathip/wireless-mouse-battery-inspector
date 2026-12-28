# Regenerates app.ico from mouse.png (black line art on transparent, 512x512).
# Each size: dark rounded tile + white glyph, so it reads on both light and dark taskbars.
# Small sizes thicken the strokes (dilation) so lines stay >= ~1.3 px after downscaling.
# Usage: powershell -ExecutionPolicy Bypass -File src\Tray.Windows\Assets\make-icon.ps1
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.IO; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging;
using System.Collections.Generic;

public static class IconMaker
{
    public static void Make(string pngPath, string icoPath, int[] sizes)
    {
        using (var src = new Bitmap(pngPath))
        {
            var white = Recolor(src, Color.White);
            var frames = new List<byte[]>();
            foreach (var s in sizes) frames.Add(Frame(white, s));
            Write(icoPath, sizes, frames);
            white.Dispose();
        }
    }

    static Bitmap Recolor(Bitmap src, Color c)
    {
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                dst.SetPixel(x, y, Color.FromArgb(src.GetPixel(x, y).A, c));
        return dst;
    }

    static Bitmap Render(Bitmap glyph, int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float r = Math.Max(2f, s / 5f), d = r * 2, e = s - 0.5f;
            using (var p = new GraphicsPath())
            {
                p.AddArc(0, 0, d, d, 180, 90); p.AddArc(e - d, 0, d, d, 270, 90);
                p.AddArc(e - d, e - d, d, d, 0, 90); p.AddArc(0, e - d, d, d, 90, 90); p.CloseFigure();
                using (var b = new SolidBrush(Color.FromArgb(255, 28, 28, 28))) g.FillPath(b, p);
            }
            // Glyph box: ~78% of tile height, centered.
            float gh = s * 0.78f, scale = gh / glyph.Height, gw = glyph.Width * scale;
            // Source stroke ~25 px; thicken so the scaled stroke is >= 1.3 px.
            int radius = (int)Math.Ceiling(Math.Max(0, (1.3 / scale - 25) / 2));
            var thick = radius > 0 ? Dilate(glyph, radius) : glyph;
            // Dilation grows the shape; draw the padded canvas so the glyph keeps its size.
            float pad = radius * scale;
            g.DrawImage(thick, new RectangleF((s - gw) / 2 - pad, (s - gh) / 2 - pad, gw + 2 * pad, gh + 2 * pad));
            if (!ReferenceEquals(thick, glyph)) thick.Dispose();
        }
        return bmp;
    }

    static Bitmap Dilate(Bitmap glyph, int r)
    {
        var dst = new Bitmap(glyph.Width + 2 * r, glyph.Height + 2 * r, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
            for (int dy = -r; dy <= r; dy += Math.Max(1, r / 6))
                for (int dx = -r; dx <= r; dx += Math.Max(1, r / 6))
                    if (dx * dx + dy * dy <= r * r) g.DrawImageUnscaled(glyph, r + dx, r + dy);
        return dst;
    }

    static byte[] Frame(Bitmap glyph, int s)
    {
        using (var bmp = Render(glyph, s))
        using (var ms = new MemoryStream())
        {
            if (s >= 256) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            // Classic DIB frame: BITMAPINFOHEADER, bottom-up BGRA pixels, empty AND mask.
            var w = new BinaryWriter(ms);
            int maskStride = ((s + 31) / 32) * 4;
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32); w.Write(0);
            w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < s; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            w.Write(new byte[maskStride * s]);
            return ms.ToArray();
        }
    }

    static void Write(string path, int[] sizes, List<byte[]> frames)
    {
        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32); w.Write(frames[i].Length); w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var f in frames) w.Write(f);
        }
    }
}
'@
$dir = $PSScriptRoot
[IconMaker]::Make((Join-Path $dir "mouse.png"), (Join-Path $dir "app.ico"), [int[]](16, 20, 24, 32, 40, 48, 64, 256))
Get-Item (Join-Path $dir "app.ico") | Select-Object Name, Length
