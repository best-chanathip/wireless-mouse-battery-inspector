using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using PeripheralBattery.Application;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tray.Windows;

internal enum IconTone { Green, Yellow, Orange, Red, Charging, Inactive, Neutral }

/// <summary>
/// What a device icon shows. Number/Label null = hidden. Equal values render identical icons (used to skip redraws).
/// Layout adapts to the visible elements and picture shape.
/// </summary>
internal readonly record struct IconSpec(string? Number, string? Label, int? Level, IconTone Tone, TrayPicture Picture, int Size);

internal static class TrayPresentation
{
    public const int MaxTooltipLength = 127;
    private static readonly Color TileColor = Color.FromArgb(235, 28, 28, 28);
    private static readonly Color LabelColor = Color.FromArgb(235, 235, 235);
    // Three columns by seven rows, with a blank column between glyphs.
    private static readonly string[] NumberGlyphs =
    [
        "111101101101101101111", // 0
        "010110010010010010111", // 1
        "111001001111100100111", // 2
        "111001001111001001111", // 3
        "101101101111001001001", // 4
        "111100100111001001111", // 5
        "111100100111101101111", // 6
        "111001001010010010010", // 7
        "111101101111101101111", // 8
        "111101101111001001111", // 9
        "111001001010010000010", // ?
        "000000000111000000000", // -
    ];

    public static IconSpec SpecFor(DeviceStatus s, TrayPicture picture, bool showNumber, string? label, bool colorCoded, int size)
    {
        var fresh = s.Current.Quality == ReadingQuality.Fresh && s.Current.Percentage is not null;
        var level = fresh ? s.Current.Percentage : s.LastSuccessful?.Percentage;

        IconTone tone;
        if (!fresh) tone = IconTone.Inactive;
        else if (!colorCoded) tone = IconTone.Neutral;
        else if (s.Current.ChargeState is ChargeState.Charging) tone = IconTone.Charging;
        else tone = ToneForLevel(level!.Value);

        // Something must carry the battery information.
        if (picture == TrayPicture.None) showNumber = true;

        // Stale values are still shown (greyed) so the user keeps context; unknown is "?" and never 0.
        var number = showNumber ? level?.ToString() ?? "?" : null;
        return new IconSpec(number, string.IsNullOrWhiteSpace(label) ? null : label, level, tone, picture, size);
    }

    /// <summary>4 bands: 76–100 green, 51–75 yellow, 26–50 orange, 0–25 red.</summary>
    public static IconTone ToneForLevel(int level) => level switch
    {
        > 75 => IconTone.Green,
        > 50 => IconTone.Yellow,
        > 25 => IconTone.Orange,
        _ => IconTone.Red,
    };

    public static string BatteryText(BatteryReading r)
    {
        if (r.Percentage is not { } p) return "--";
        return (r.Accuracy == PercentageAccuracy.Approximate ? "~" : "") + p + "%";
    }

    public static string StatusText(DeviceStatus s)
    {
        var c = s.Current;
        if (c.Quality == ReadingQuality.Fresh)
            return c.ChargeState switch
            {
                ChargeState.Charging => "Charging",
                ChargeState.Full => "Full",
                _ => "On battery",
            };

        var reason = c.ConnectionState == ConnectionState.Offline ? "Offline / asleep" : c.Quality switch
        {
            ReadingQuality.Unsupported => "Battery not supported",
            ReadingQuality.Error => "Read error",
            _ => "Unavailable",
        };
        return c.ErrorCode is null ? reason : $"{reason} ({c.ErrorCode})";
    }

    public static string Tooltip(string name, DeviceStatus s)
    {
        var lines = new List<string> { name };
        if (s.Current.Quality == ReadingQuality.Fresh && s.Current.Percentage is not null)
        {
            lines.Add($"{BatteryText(s.Current)} · {StatusText(s)}");
        }
        else
        {
            lines.Add(StatusText(s));
            if (s.LastSuccessful is { } last)
                lines.Add($"Last: {BatteryText(last)} at {last.ObservedAtUtc.ToLocalTime():HH:mm}");
        }
        var text = string.Join("\n", lines);
        return text.Length <= MaxTooltipLength ? text : text[..(MaxTooltipLength - 1)] + "…";
    }

    public static Color ColorOf(IconTone tone) => tone switch
    {
        IconTone.Green => Color.FromArgb(76, 217, 100),
        IconTone.Yellow => Color.FromArgb(255, 214, 10),
        IconTone.Orange => Color.FromArgb(255, 149, 0),
        IconTone.Red => Color.FromArgb(255, 69, 58),
        IconTone.Charging => Color.FromArgb(64, 200, 255),
        IconTone.Inactive => Color.FromArgb(150, 150, 150),
        _ => Color.White,
    };

    public static Icon Render(IconSpec spec)
    {
        using var bmp = RenderBitmap(spec);
        var hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>Draws on a dark rounded tile so the icon is readable on light and dark taskbars.</summary>
    public static Bitmap RenderBitmap(IconSpec spec)
    {
        var size = spec.Size;
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using (var bg = RoundedRect(new RectangleF(0, 0, size - 0.5f, size - 0.5f), Math.Max(2, size / 5f)))
        using (var bgBrush = new SolidBrush(TileColor))
            g.FillPath(bgBrush, bg);

        var color = ColorOf(spec.Tone);
        foreach (var (kind, rect) in Layout(spec, size))
        {
            switch (kind)
            {
                case Part.Label: DrawLabel(g, spec.Label!, LabelColor, rect); break;
                case Part.Number: DrawNumber(g, spec.Number!, color, rect); break;
                case Part.Picture when spec.Picture == TrayPicture.Mouse: DrawMouse(g, spec.Level, color, rect); break;
                case Part.Picture: DrawBattery(g, spec.Level, color, rect); break;
            }
        }
        return bmp;
    }

    internal enum Part { Label, Picture, Number }

    internal static IEnumerable<(Part Kind, RectangleF Rect)> Layout(IconSpec spec, int size)
    {
        var inset = size / 32f;
        var c = RectangleF.Inflate(new RectangleF(0, 0, size, size), -inset, -inset);
        var hasPic = spec.Picture != TrayPicture.None;
        var hasLabel = spec.Label is not null;
        var hasNum = spec.Number is not null;

        var top = c;
        if (hasNum)
        {
            if (!hasPic && !hasLabel)
            {
                yield return (Part.Number, c);
                yield break;
            }
            var topH = c.Height * 0.45f;
            top = new RectangleF(c.X, c.Y, c.Width, topH);
            yield return (Part.Number, new RectangleF(c.X, c.Y + topH, c.Width, c.Height - topH));
        }

        if (hasLabel && hasPic)
        {
            if (!hasNum && spec.Picture == TrayPicture.Battery)
            {
                var gap = size / 16f;
                var labelH = (top.Height - gap) * 0.46f;
                yield return (Part.Label, new RectangleF(top.X, top.Y, top.Width, labelH));
                yield return (Part.Picture, new RectangleF(top.X, top.Y + labelH + gap, top.Width, top.Height - labelH - gap));
                yield break;
            }
            var labelW = top.Width * (spec.Label!.Length > 1 ? 0.6f : 0.4f);
            yield return (Part.Label, new RectangleF(top.X, top.Y, labelW, top.Height));
            yield return (Part.Picture, new RectangleF(top.X + labelW, top.Y, top.Width - labelW, top.Height));
        }
        else if (hasLabel)
        {
            yield return (Part.Label, top);
        }
        else if (hasPic)
        {
            yield return (Part.Picture, top);
        }
    }

    private static void DrawLabel(Graphics g, string text, Color color, RectangleF box)
    {
        using var path = new GraphicsPath();
        using var font = new FontFamily("Segoe UI");
        path.AddString(text, font, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
        var x = box.X + (box.Width - bounds.Width * scale) / 2f - bounds.X * scale;
        var y = box.Y + (box.Height - bounds.Height * scale) / 2f - bounds.Y * scale;
        using var transform = new Matrix(scale, 0, 0, scale, x, y);
        path.Transform(transform);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static void DrawText(Graphics g, string text, Color color, RectangleF box)
    {
        var format = StringFormat.GenericTypographic;
        var fontSize = box.Height * 1.3f;
        Font font;
        SizeF m;
        while (true)
        {
            font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
            m = g.MeasureString(text, font, PointF.Empty, format);
            if ((m.Width <= box.Width + 0.5f && m.Height <= box.Height * 1.15f) || fontSize <= 4) break;
            font.Dispose();
            fontSize -= 0.5f;
        }

        using (font)
        using (var brush = new SolidBrush(color))
            g.DrawString(text, font, brush, box.X + (box.Width - m.Width) / 2f, box.Y + (box.Height - m.Height) / 2f, format);
    }

    private static void DrawNumber(Graphics g, string text, Color color, RectangleF box)
    {
        // A tiny pixel font remains legible where normal font metrics waste much of a 16 px tray icon.
        var indices = text.Select(c => c switch
        {
            >= '0' and <= '9' => c - '0',
            '?' => 10,
            '-' => 11,
            _ => -1,
        }).ToArray();
        if (indices.Any(i => i < 0) || indices.Length == 0)
        {
            DrawText(g, text, color, box);
            return;
        }

        var columns = indices.Length * 4 - 1;
        var scale = Math.Min(box.Width / columns, box.Height / 7f);
        var left = box.X + (box.Width - columns * scale) / 2f;
        var top = box.Y + (box.Height - 7 * scale) / 2f;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        using var brush = new SolidBrush(color);
        for (var n = 0; n < indices.Length; n++)
        for (var y = 0; y < 7; y++)
        for (var x = 0; x < 3; x++)
        {
            if (NumberGlyphs[indices[n]][y * 3 + x] != '1') continue;
            var x1 = (int)MathF.Round(left + (n * 4 + x) * scale);
            var x2 = (int)MathF.Round(left + (n * 4 + x + 1) * scale);
            var y1 = (int)MathF.Round(top + y * scale);
            var y2 = (int)MathF.Round(top + (y + 1) * scale);
            g.FillRectangle(brush, x1, y1, x2 - x1, y2 - y1);
        }
        g.Restore(state);
    }

    /// <summary>Upright mouse outline filled from the bottom according to the level.</summary>
    private static void DrawMouse(Graphics g, int? level, Color color, RectangleF box)
    {
        const float aspect = 0.65f;
        var h = Math.Min(box.Height, box.Width / aspect);
        var w = h * aspect;
        var stroke = Math.Max(1f, h / 9f);
        var body = new RectangleF(box.X + (box.Width - w) / 2f + stroke / 2, box.Y + (box.Height - h) / 2f + stroke / 2, w - stroke, h - stroke);

        using var path = RoundedRect(body, body.Width / 2f);
        using var brush = new SolidBrush(color);
        if (level is { } l)
        {
            var state = g.Save();
            g.SetClip(path);
            var fillH = body.Height * Math.Clamp(l, 0, 100) / 100f;
            g.FillRectangle(brush, body.X, body.Bottom - fillH, body.Width, fillH);
            g.Restore(state);
        }
        using var pen = new Pen(color, stroke);
        g.DrawPath(pen, path);

        if (h >= 10)
        {
            // Wheel: background-colored when it sits inside the filled area.
            var wheelBottom = body.Y + body.Height * 0.38f;
            var filledTop = body.Bottom - body.Height * Math.Clamp(level ?? 0, 0, 100) / 100f;
            using var wheel = new Pen(filledTop <= wheelBottom ? TileColor : color, Math.Max(1f, stroke * 0.8f));
            var cx = body.X + body.Width / 2f;
            g.DrawLine(wheel, cx, body.Y + stroke * 0.5f, cx, wheelBottom);
        }
    }

    /// <summary>Horizontal battery (body + terminal) filled from the left according to the level.</summary>
    private static void DrawBattery(Graphics g, int? level, Color color, RectangleF box)
    {
        const float aspect = 1.9f;
        var w = Math.Min(box.Width, box.Height * aspect);
        var h = w / aspect;
        var stroke = Math.Max(1f, h / 7f);
        var nub = Math.Max(1f, w / 10f);
        var body = new RectangleF(box.X + (box.Width - w) / 2f + stroke / 2, box.Y + (box.Height - h) / 2f + stroke / 2, w - nub - stroke, h - stroke);

        using var pen = new Pen(color, stroke);
        using var brush = new SolidBrush(color);
        g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
        g.FillRectangle(brush, body.Right + stroke / 2, body.Y + body.Height * 0.28f, nub, body.Height * 0.44f);
        if (level is { } l)
        {
            var inner = RectangleF.Inflate(body, -stroke, -stroke);
            if (inner.Width > 0 && inner.Height > 0)
                g.FillRectangle(brush, inner.X, inner.Y, inner.Width * Math.Clamp(l, 0, 100) / 100f, inner.Height);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
