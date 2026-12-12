using System.Security.Cryptography;
using System.Text;
using FocusGuard.Models;
using SkiaSharp;

namespace FocusGuard.Services;

/// <summary>
/// Generates crisp 64x64 rounded PNG badge icons via SkiaSharp so every app and website
/// row always displays a polished image even for Browser Tab, localhost, or offline sites.
/// </summary>
public static class FallbackIconGenerator
{
    private static readonly (SKColor Bg, SKColor Accent)[] Palette =
    [
        (new SKColor(217, 83, 47),  new SKColor(255, 255, 255)), // Terracotta
        (new SKColor(37, 99, 235),  new SKColor(255, 255, 255)), // Cobalt
        (new SKColor(16, 185, 129), new SKColor(255, 255, 255)), // Emerald
        (new SKColor(139, 92, 246), new SKColor(255, 255, 255)), // Violet
        (new SKColor(217, 119, 6),  new SKColor(255, 255, 255)), // Amber
        (new SKColor(14, 165, 233), new SKColor(255, 255, 255)), // Sky
        (new SKColor(225, 29, 72),  new SKColor(255, 255, 255)), // Rose
        (new SKColor(71, 85, 105),  new SKColor(255, 255, 255)), // Slate
    ];

    public static string EnsureSiteFallbackIcon(string domainOrLabel, string cacheDir)
    {
        var key = domainOrLabel.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(key)) key = "web";

        var kind = ClassifySiteKind(key);
        var safeName = "site_" + kind + "_" + ComputeShortHash(key) + ".png";
        var path = Path.Combine(cacheDir, safeName);
        if (File.Exists(path))
            return path;

        Directory.CreateDirectory(cacheDir);
        using var surface = SKSurface.Create(new SKImageInfo(64, 64));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        switch (kind)
        {
            case "browsertab":
                DrawBrowserTabIcon(canvas);
                break;
            case "document":
                DrawDocumentIcon(canvas);
                break;
            case "localhost":
                DrawLocalhostIcon(canvas);
                break;
            default:
                var letter = ExtractInitial(domainOrLabel, 'W');
                var (bg, fg) = PickColor(key);
                DrawMonogramBadge(canvas, letter, bg, fg);
                break;
        }

        SavePng(surface, path);
        return path;
    }

    public static string EnsureAppFallbackIcon(string processName, string friendlyName, AppCategory category, string cacheDir)
    {
        var key = $"{processName}|{category}".ToLowerInvariant();
        var safeName = "app_" + ComputeShortHash(key) + ".png";
        var path = Path.Combine(cacheDir, safeName);
        if (File.Exists(path))
            return path;

        Directory.CreateDirectory(cacheDir);
        using var surface = SKSurface.Create(new SKImageInfo(64, 64));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var label = string.IsNullOrWhiteSpace(friendlyName) ? processName : friendlyName;
        var initial = ExtractInitial(label, 'A');
        var bg = category switch
        {
            AppCategory.Development   => new SKColor(16, 185, 129),
            AppCategory.Productivity  => new SKColor(37, 99, 235),
            AppCategory.Browsers      => new SKColor(217, 83, 47),
            AppCategory.Social        => new SKColor(225, 29, 72),
            AppCategory.Entertainment => new SKColor(217, 119, 6),
            AppCategory.Games         => new SKColor(139, 92, 246),
            _                         => new SKColor(71, 85, 105),
        };
        DrawMonogramBadge(canvas, initial, bg, SKColors.White);

        SavePng(surface, path);
        return path;
    }

    private static string ClassifySiteKind(string lowerKey)
    {
        if (lowerKey is "browser tab" or "new-tab & internal")
            return "browsertab";
        if (lowerKey is "local document" or "local-file")
            return "document";
        if (lowerKey.StartsWith("localhost", StringComparison.Ordinal) ||
            lowerKey.StartsWith("127.0.0.1", StringComparison.Ordinal) ||
            lowerKey.StartsWith("192.168.", StringComparison.Ordinal))
            return "localhost";
        return "domain";
    }

    private static void DrawBrowserTabIcon(SKCanvas canvas)
    {
        // Sleek dark slate tile + multi-layer browser tab & terracotta dot accent
        DrawRoundedTile(canvas, new SKColor(30, 34, 42));

        using var framePaint = new SKPaint
        {
            Color = new SKColor(235, 238, 245),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3.2f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(13, 16, 51, 48), 7, 7), framePaint);

        using var barPaint = new SKPaint
        {
            Color = new SKColor(58, 65, 80),
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(15, 18, 49, 28), 5, 5), barPaint);

        using var activeTabPaint = new SKPaint
        {
            Color = new SKColor(217, 83, 47),
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(17, 19, 34, 26), 3, 3), activeTabPaint);

        using var plusPaint = new SKPaint
        {
            Color = new SKColor(245, 246, 248),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawLine(32, 34, 32, 42, plusPaint);
        canvas.DrawLine(28, 38, 36, 38, plusPaint);
    }

    private static void DrawDocumentIcon(SKCanvas canvas)
    {
        DrawRoundedTile(canvas, new SKColor(37, 99, 235));

        using var paperPaint = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var path = new SKPath();
        path.MoveTo(20, 14);
        path.LineTo(38, 14);
        path.LineTo(46, 22);
        path.LineTo(46, 50);
        path.LineTo(20, 50);
        path.Close();
        canvas.DrawPath(path, paperPaint);

        using var linePaint = new SKPaint
        {
            Color = new SKColor(147, 197, 253),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawLine(25, 29, 41, 29, linePaint);
        canvas.DrawLine(25, 36, 41, 36, linePaint);
        canvas.DrawLine(25, 43, 36, 43, linePaint);
    }

    private static void DrawLocalhostIcon(SKCanvas canvas)
    {
        DrawRoundedTile(canvas, new SKColor(15, 41, 34));

        using var strokePaint = new SKPaint
        {
            Color = new SKColor(52, 211, 153),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };
        using var chevron = new SKPath();
        chevron.MoveTo(18, 24);
        chevron.LineTo(28, 32);
        chevron.LineTo(18, 40);
        canvas.DrawPath(chevron, strokePaint);
        canvas.DrawLine(33, 40, 46, 40, strokePaint);
    }

    private static void DrawMonogramBadge(SKCanvas canvas, string letter, SKColor bg, SKColor fg)
    {
        DrawRoundedTile(canvas, bg);

        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, 31f);
        using var textPaint = new SKPaint
        {
            Color = fg,
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };
        var metrics = font.Metrics;
        var baseline = 32f - (metrics.Ascent + metrics.Descent) / 2f;
        canvas.DrawText(letter, 32f, baseline, SKTextAlign.Center, font, textPaint);
    }

    private static void DrawRoundedTile(SKCanvas canvas, SKColor fill)
    {
        using var bgPaint = new SKPaint { Color = fill, Style = SKPaintStyle.Fill, IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(2, 2, 62, 62), 14, 14), bgPaint);

        using var glossPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 28),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(2.75f, 2.75f, 61.25f, 61.25f), 14, 14), glossPaint);
    }

    private static (SKColor Bg, SKColor Fg) PickColor(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Palette[hash[0] % Palette.Length];
    }

    private static string ExtractInitial(string input, char fallback)
    {
        foreach (var ch in input)
        {
            if (char.IsLetterOrDigit(ch))
                return char.ToUpperInvariant(ch).ToString();
        }
        return fallback.ToString();
    }

    private static string ComputeShortHash(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash[..6]).ToLowerInvariant();
    }

    private static void SavePng(SKSurface surface, string path)
    {
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        data.SaveTo(stream);
    }
}
