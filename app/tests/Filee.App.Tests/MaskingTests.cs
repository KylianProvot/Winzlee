using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Filee.App.Controls;
using Filee.App.Services;
using Filee.App.ViewModels;
using Filee.App.ViewModels.Pages;
using Filee.App.Views;
using Filee.App.Views.Pages;
using Filee.Core.Localization;
using ImageMagick;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace Filee.App.Tests;

public class MaskingTests
{
    [Theory]
    [InlineData(MaskTool.Rectangle)]
    [InlineData(MaskTool.Blur)]
    [InlineData(MaskTool.Pixelate)]
    [InlineData(MaskTool.Scribble)]
    public void Effects_modify_the_requested_pixels_at_full_resolution(MaskTool tool)
    {
        var path = Path.GetTempFileName();
        try
        {
            WriteImage(path, 64, 40);
            var source = ImageMasker.Load(path, CancellationToken.None);
            var points = tool == MaskTool.Scribble ? new SKPoint[] { new(20, 20), new(44, 20) } : [new(14, 8), new(50, 32)];
            using var original = SKBitmap.Decode(source.Original);
            using var result = SKBitmap.Decode(ImageMasker.Render(source, [new(tool, points, tool == MaskTool.Rectangle ? 100 : 8, SKColors.Blue)], false, CancellationToken.None));
            Assert.Equal((64, 40), (result.Width, result.Height));
            Assert.Equal(original.GetPixel(2, 2), result.GetPixel(2, 2));
            Assert.NotEqual(original.GetPixel(30, 20), result.GetPixel(30, 20));
            if (tool is MaskTool.Rectangle or MaskTool.Scribble)
                Assert.Equal(SKColors.Blue, result.GetPixel(30, 20));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Png_export_strips_source_metadata_and_never_replaces_existing_files()
    {
        var folder = Directory.CreateTempSubdirectory("winzlee-mask-");
        try
        {
            var input = Path.Combine(folder.FullName, "picture.png");
            using (var picture = new MagickImage(MagickColors.White, 60, 30))
            {
                picture.Comment = "original-private-caption";
                picture.Write(input);
            }
            var source = ImageMasker.Load(input, CancellationToken.None);
            Assert.Contains("original-private-caption", System.Text.Encoding.Latin1.GetString(source.Original));
            var bytes = ImageMasker.Render(source, [new(MaskTool.Rectangle, [new(1, 1), new(45, 28)], 100, SKColors.Black)], false, CancellationToken.None);
            Assert.DoesNotContain("original-private-caption", System.Text.Encoding.Latin1.GetString(bytes));
            Assert.Throws<IOException>(() => ImageMasker.SaveCopy(input, bytes));
            Assert.Equal(source.Original, File.ReadAllBytes(input));
            var output = Path.Combine(folder.FullName, "masked.png");
            ImageMasker.SaveCopy(output, bytes);
            Assert.Equal(bytes, File.ReadAllBytes(output));
            Assert.Equal(2, folder.GetFiles().Length);
        }
        finally { folder.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task Drawing_editing_undo_and_switching_tabs_preserve_the_masks()
    {
        TestServices.EnsureInitialized("fr");
        var path = Path.GetTempFileName();
        using var vm = new MainWindowViewModel(AppHost.Services, AppHost.Get<ILocalizer>(), AppHost.Get<UpdateService>());
        var window = new MainWindow { DataContext = vm, Width = 1120, Height = 780 };
        try
        {
            WriteImage(path, 400, 200);
            window.Show();
            vm.Navigate("masking");
            RenderTests.Pump();
            var model = Assert.IsType<MaskingPageViewModel>(vm.CurrentPage);
            Assert.Equal("Masquage", vm.SelectedItem.Title);
            await model.OpenAsync(path);
            RenderTests.Pump();
            var page = Assert.Single(window.GetVisualDescendants().OfType<MaskingPage>());
            var control = Assert.IsType<MaskingCanvas>(page.FindControl<MaskingCanvas>("Picture"));
            var image = control.ImageBounds;
            Assert.True(image.Width > 0);
            Point At(double x, double y) => control.TranslatePoint(new Point(image.X + x * image.Width, image.Y + y * image.Height), window)!.Value;
            void Drag(Point from, Point to)
            {
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, MouseButton.Left);
                RenderTests.Pump();
            }
            Drag(At(.2, .2), At(.5, .6));
            var first = Assert.Single(model.Regions);
            Assert.Equal(100, first.Strength);
            model.SelectMode = true;
            Drag(At(.3, .4), At(.4, .45));
            var moved = Assert.Single(model.Regions);
            Assert.True(moved.Bounds.Left > first.Bounds.Left);
            model.Strength = 50;
            model.ApplyCommand.Execute(null);
            Assert.Equal(50, Assert.Single(model.Regions).Strength);
            model.UndoCommand.Execute(null);
            Assert.Equal(100, Assert.Single(model.Regions).Strength);
            model.RedoCommand.Execute(null);
            Assert.Equal(50, Assert.Single(model.Regions).Strength);
            vm.Navigate("home");
            vm.Navigate("masking");
            Assert.Same(model, vm.CurrentPage);
            Assert.Single(model.Regions);
            Assert.True(model.CanExport);
        }
        finally
        {
            window.Close();
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task Bad_input_does_not_replace_the_current_document()
    {
        TestServices.EnsureInitialized();
        var path = Path.GetTempFileName();
        var invalid = Path.GetTempFileName();
        using var vm = new MaskingPageViewModel(AppHost.Get<ILocalizer>(), NullLogger<MaskingPageViewModel>.Instance);
        try
        {
            WriteImage(path, 64, 40);
            await vm.OpenAsync(path);
            vm.Add([new(5, 5), new(20, 25)]);
            var prior = vm.FileName;
            await vm.OpenAsync(invalid);
            Assert.Equal(prior, vm.FileName);
            Assert.Single(vm.Regions);
            Assert.True(vm.CanExport);
        }
        finally
        {
            File.Delete(path);
            File.Delete(invalid);
        }
    }

    private static void WriteImage(string path, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            bitmap.SetPixel(x, y, (x + y) % 2 == 0 ? SKColors.Red : SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, png.ToArray());
    }
}
