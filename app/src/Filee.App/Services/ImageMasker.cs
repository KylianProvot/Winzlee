using SkiaSharp;

namespace Filee.App.Services;

public enum MaskTool { Rectangle, Blur, Pixelate, Scribble }

internal sealed record MaskRegion(MaskTool Tool, SKPoint[] Points, int Strength, SKColor Color)
{
    public float StrokeWidth => 1 + Strength * .65f;

    public SKRect Bounds
    {
        get
        {
            var box = new SKRect(Points[0].X, Points[0].Y, Points[0].X, Points[0].Y);
            foreach (var point in Points)
                box = new(Math.Min(box.Left, point.X), Math.Min(box.Top, point.Y),
                    Math.Max(box.Right, point.X), Math.Max(box.Bottom, point.Y));
            if (Tool == MaskTool.Scribble)
                box.Inflate(StrokeWidth / 2, StrokeWidth / 2);
            return box;
        }
    }

    public MaskRegion Move(SKPoint offset) => this with { Points = Points.Select(point => point + offset).ToArray() };
}

internal sealed record MaskImage(byte[] Original, byte[] Preview, int Width, int Height);

internal static class ImageMasker
{
    private const int MaxFileBytes = 64 * 1024 * 1024;
    private const long MaxPixels = 40_000_000;
    private const int PreviewSide = 1400;

    public static MaskImage Load(string path, CancellationToken ct)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > MaxFileBytes)
            throw new InvalidDataException();
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        using var bitmap = Decode(bytes);
        var scale = Math.Min(1, (double)PreviewSide / Math.Max(bitmap.Width, bitmap.Height));
        if (scale == 1)
            return new(bytes, Encode(bitmap), bitmap.Width, bitmap.Height);

        using var surface = MakeSurface((int)Math.Max(1, bitmap.Width * scale), (int)Math.Max(1, bitmap.Height * scale));
        using var image = SKImage.FromBitmap(bitmap);
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(image, SKRect.Create(surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var preview = surface.Snapshot();
        return new(bytes, Encode(preview), bitmap.Width, bitmap.Height);
    }

    private static SKBitmap Decode(byte[] bytes)
    {
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
        if ((long)codec.Info.Width * codec.Info.Height is <= 0 or > MaxPixels || codec.FrameCount > 1)
            throw new InvalidDataException();
        using var colorSpace = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colorSpace);
        var decoded = new SKBitmap(info);
        if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            decoded.Dispose();
            throw new InvalidDataException();
        }

        if (codec.EncodedOrigin == SKEncodedOrigin.TopLeft)
            return decoded;

        using var source = decoded;
        var transposed = codec.EncodedOrigin >= SKEncodedOrigin.LeftTop;
        var upright = new SKBitmap(info.WithSize(transposed ? info.Height : info.Width, transposed ? info.Width : info.Height));
        using var canvas = new SKCanvas(upright);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        canvas.SetMatrix(HistoryThumbnails.Upright(codec.EncodedOrigin, info.Width, info.Height));
        canvas.DrawBitmap(source, 0, 0, paint);
        return upright;
    }

    public static byte[] Render(MaskImage image, IReadOnlyList<MaskRegion> regions, bool preview, CancellationToken ct)
    {
        using var bitmap = Decode(preview ? image.Preview : image.Original);
        using var surface = MakeSurface(bitmap.Width, bitmap.Height);
        var canvas = surface.Canvas;
        using var replace = new SKPaint { BlendMode = SKBlendMode.Src };
        canvas.DrawBitmap(bitmap, 0, 0, replace);
        var x = (float)bitmap.Width / image.Width;
        var y = (float)bitmap.Height / image.Height;
        var scale = Math.Min(x, y);
        foreach (var region in regions)
        {
            ct.ThrowIfCancellationRequested();
            var bounds = region.Bounds;
            var box = new SKRect(MathF.Floor(bounds.Left * x), MathF.Floor(bounds.Top * y),
                MathF.Ceiling(bounds.Right * x), MathF.Ceiling(bounds.Bottom * y));
            box.Intersect(SKRect.Create(bitmap.Width, bitmap.Height));
            if (box.IsEmpty)
                continue;

            if (region.Tool == MaskTool.Rectangle)
            {
                using var paint = new SKPaint { Color = region.Color.WithAlpha((byte)Math.Round(region.Strength * 255 / 100d)) };
                canvas.DrawRect(box, paint);
            }
            else if (region.Tool == MaskTool.Scribble)
            {
                using var ink = new SKPaint { Color = region.Color, IsAntialias = true, StrokeWidth = region.StrokeWidth * scale,
                    StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Style = SKPaintStyle.Stroke };
                using var path = new SKPath();
                path.MoveTo(region.Points[0].X * x, region.Points[0].Y * y);
                foreach (var point in region.Points.Skip(1))
                    path.LineTo(point.X * x, point.Y * y);
                if (region.Points.Length == 1)
                {
                    ink.Style = SKPaintStyle.Fill;
                    canvas.DrawCircle(region.Points[0].X * x, region.Points[0].Y * y, ink.StrokeWidth / 2, ink);
                }
                else
                    canvas.DrawPath(path, ink);
            }
            else
            {
                using var current = surface.Snapshot();
                canvas.Save();
                canvas.ClipRect(box);
                if (region.Tool == MaskTool.Blur)
                {
                    var sigma = Math.Max(.25f, (1 + region.Strength * .35f) * scale);
                    using var blur = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
                    using var paint = new SKPaint { BlendMode = SKBlendMode.Src, ImageFilter = blur };
                    canvas.DrawImage(current, 0, 0, paint);
                }
                else
                {
                    var block = Math.Max(1, (2 + region.Strength) * scale);
                    var width = (int)Math.Ceiling(box.Width / block);
                    var height = (int)Math.Ceiling(box.Height / block);
                    using var reduced = MakeSurface(width, height);
                    reduced.Canvas.DrawImage(current, box, SKRect.Create(width, height),
                        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), replace);
                    using var blocks = reduced.Snapshot();
                    canvas.DrawImage(blocks, box, new SKSamplingOptions(SKFilterMode.Nearest), replace);
                }
                canvas.Restore();
            }
        }
        ct.ThrowIfCancellationRequested();
        using var result = surface.Snapshot();
        return Encode(result);
    }

    public static void SaveCopy(string destination, byte[] png)
    {
        // A new name and an atomic move protect the source, including names that alias it on disk.
        var target = Path.GetFullPath(destination);
        if (!Path.GetExtension(target).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A masked copy must have a PNG extension.");
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".winzlee-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(png);
            }
            File.Move(temporary, target);
        }
        finally
        {
            if (created && File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static SKSurface MakeSurface(int width, int height) =>
        SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
        ?? throw new InvalidDataException();

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        return Encode(image);
    }

    private static byte[] Encode(SKImage image)
    {
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException();
        return encoded.ToArray();
    }
}
