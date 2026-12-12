using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Filee.App.Services;
using Filee.Core.Localization;
using QRCoder;
using SkiaSharp;

namespace Filee.App.Views.Pages;

public partial class QrCodePage : UserControl
{
    private static readonly FilePickerFileType Png = new("PNG") { Patterns = ["*.png"] };
    private static readonly FilePickerFileType LogoImages = new("PNG, JPEG, WebP") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] };
    private byte[]? _logo;
    private ILocalizer Loc => AppHost.Get<ILocalizer>();

    public QrCodePage()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => ClearPreview();
    }

    private async void PickLogo(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [LogoImages] });
            if (files.FirstOrDefault() is not { } file)
                return;
            using (file)
            await using (var stream = await file.OpenReadAsync())
            {
                using var buffer = new MemoryStream();
                var block = new byte[8192];
                int count;
                while ((count = await stream.ReadAsync(block)) > 0)
                {
                    if (buffer.Length + count > 10 * 1024 * 1024)
                        throw new InvalidDataException();
                    buffer.Write(block, 0, count);
                }
                var bytes = buffer.ToArray();
                using var data = SKData.CreateCopy(bytes);
                using var codec = SKCodec.Create(data);
                if (codec is null || codec.Info.Width > 4096 || codec.Info.Height > 4096)
                    throw new InvalidDataException();
                _logo = bytes;
            }
            RemoveLogoButton.IsEnabled = true;
            UpdatePreview();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            QrStatus.Text = Loc["tools.qr_invalid_logo"];
        }
    }

    private void RemoveLogo(object? sender, RoutedEventArgs e)
    {
        _logo = null;
        RemoveLogoButton.IsEnabled = false;
        UpdatePreview();
    }

    private void GenerateQr(object? sender, RoutedEventArgs e) => UpdatePreview();

    private async void SaveQr(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || UpdatePreview() is not { } bytes)
            return;
        try
        {
            using var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = "winzlee-qr.png", DefaultExtension = "png", FileTypeChoices = [Png],
            });
            if (file is null)
                return;
            await using var target = await file.OpenWriteAsync();
            if (target.CanSeek)
                target.SetLength(0);
            await target.WriteAsync(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            QrStatus.Text = Loc["tools.qr_save_failed"];
        }
    }

    private byte[]? UpdatePreview()
    {
        ClearPreview();
        QrStatus.Text = "";
        try
        {
            if (string.IsNullOrEmpty(QrInput.Text))
                throw new FormatException();
            if (!int.TryParse(QrSize.Text, out var size) || size is < 128 or > 2048 ||
                !int.TryParse(QrBorder.Text, out var border) || border is < 0 or > 64)
            {
                QrStatus.Text = Loc["tools.qr_numbers"];
                return null;
            }
            var bytes = RenderQr(QrInput.Text, size, border,
                ParseColor(QrForeground.Text), ParseColor(QrBackground.Text), _logo);
            using var stream = new MemoryStream(bytes);
            QrPreview.Source = new Bitmap(stream);
            return bytes;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidDataException or QRCoder.Exceptions.DataTooLongException)
        {
            QrStatus.Text = Loc["tools.qr_invalid"];
            return null;
        }
    }

    private void ClearPreview()
    {
        var previous = QrPreview.Source;
        QrPreview.Source = null;
        (previous as IDisposable)?.Dispose();
    }

    private static SKColor ParseColor(string? text)
    {
        var hex = text?.Trim().TrimStart('#');
        if (hex is not { Length: 6 } || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new FormatException();
        return new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    internal static byte[] RenderQr(string text, int size, int border, SKColor foreground, SKColor background, byte[]? logo)
    {
        using var qr = QRCodeGenerator.GenerateQrCode(text, logo is null ? QRCodeGenerator.ECCLevel.M : QRCodeGenerator.ECCLevel.H,
            forceUtf8: true);
        var cells = qr.ModuleMatrix;
        var cell = (size - border * 2) / cells.Count;
        if (cell < 2 || foreground == background)
            throw new FormatException();
        var origin = (size - cells.Count * cell) / 2;
        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        var canvas = surface.Canvas;
        canvas.Clear(foreground);
        using var paint = new SKPaint { Color = background };
        canvas.DrawRect(border, border, size - 2 * border, size - 2 * border, paint);
        paint.Color = foreground;
        for (var y = 0; y < cells.Count; y++)
        for (var x = 0; x < cells.Count; x++)
            if (cells[y][x])
                canvas.DrawRect(origin + x * cell, origin + y * cell, cell, cell, paint);

        if (logo is not null)
        {
            using var bitmap = SKBitmap.Decode(logo) ?? throw new InvalidDataException();
            using var image = SKImage.FromBitmap(bitmap);
            var available = (cells.Count - 8) * cell * 0.18f;
            var scale = available / Math.Max(bitmap.Width, bitmap.Height);
            var width = bitmap.Width * scale;
            var height = bitmap.Height * scale;
            var destination = SKRect.Create((size - width) / 2, (size - height) / 2, width, height);
            var padding = destination;
            padding.Inflate(cell, cell);
            paint.Color = background;
            canvas.DrawRect(padding, paint);
            canvas.DrawImage(image, destination, new SKSamplingOptions(SKFilterMode.Linear));
        }
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
