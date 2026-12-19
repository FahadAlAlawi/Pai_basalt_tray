using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace PaiBasaltTray.UI;

public enum IconState { Stopped, Starting, Ready, Busy, Asleep, Paused, Error }

/// <summary>Рисование иконок (Skia): тёмный скруглённый квадрат + шестиугольник цвета состояния.</summary>
public static class TrayIconRenderer
{
    public static Color ColorOf(IconState s) => s switch
    {
        IconState.Stopped => Color.Parse("#56616C"),
        IconState.Starting => Color.Parse("#E9C341"),
        IconState.Ready => Color.Parse("#A3B84B"),
        IconState.Busy => Color.Parse("#F2662B"),
        IconState.Asleep => Color.Parse("#6E9CC9"),
        IconState.Paused => Color.Parse("#6E9CC9"),
        IconState.Error => Color.Parse("#D93A5B"),
        _ => Color.Parse("#7E8993"),
    };

    private static readonly Dictionary<(IconState, int), byte[]> Cache = new();

    public static byte[] RenderPng(IconState state, int size)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue((state, size), out var cached)) return cached;
        }
        using var bmp = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            float pad = Math.Max(0.5f, size * 0.03f);
            var bgRect = new SKRect(pad, pad, size - pad, size - pad);
            using var bgPaint = new SKPaint { Color = new SKColor(0x0E, 0x11, 0x14), IsAntialias = true };
            canvas.DrawRoundRect(bgRect, size * 0.24f, size * 0.24f, bgPaint);
            if (size >= 24)
            {
                using var border = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, 50),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(1f, size * 0.018f),
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(bgRect, size * 0.24f, size * 0.24f, border);
            }

            // шестиугольник (pointy-top) цвета состояния с градиентом
            var c = new SKPoint(size / 2f, size / 2f);
            float r = size * 0.29f;
            using var hex = new SKPath();
            for (int i = 0; i < 6; i++)
            {
                double a = Math.PI / 180.0 * (60 * i - 90);
                var p = new SKPoint(c.X + (float)(r * Math.Cos(a)), c.Y + (float)(r * Math.Sin(a)));
                if (i == 0) hex.MoveTo(p); else hex.LineTo(p);
            }
            hex.Close();
            var col = ColorOf(state);
            var baseCol = new SKColor(col.R, col.G, col.B, col.A);
            var lightCol = new SKColor(
                (byte)Math.Min(255, col.R + (255 - col.R) * 0.3),
                (byte)Math.Min(255, col.G + (255 - col.G) * 0.3),
                (byte)Math.Min(255, col.B + (255 - col.B) * 0.3), 255);
            using var shader = SKShader.CreateLinearGradient(
                new SKPoint(0, size * 0.18f), new SKPoint(0, size * 0.82f),
                new[] { lightCol, baseCol }, new float[] { 0f, 1f }, SKShaderTileMode.Clamp);
            using var fill = new SKPaint { Shader = shader, IsAntialias = true };
            canvas.DrawPath(hex, fill);

            if (size >= 32 && state is IconState.Ready or IconState.Busy)
            {
                using var spark = new SKPaint { Color = new SKColor(255, 255, 255, 80), IsAntialias = true };
                float ir = r * 0.28f;
                canvas.DrawCircle(c, ir, spark);
            }
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = data.ToArray();
        lock (Cache) Cache[(state, size)] = bytes;
        return bytes;
    }

    public static WindowIcon GetIcon(IconState state, int size = 32) => new(new MemoryStream(RenderPng(state, size)));

    public static Bitmap RenderBitmap(IconState state, int size = 64) => new(new MemoryStream(RenderPng(state, size)));
}
