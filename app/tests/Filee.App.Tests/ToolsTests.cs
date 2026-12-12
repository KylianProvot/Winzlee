using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Filee.App.Services;
using Filee.App.Services.Connect;
using Filee.App.Views;
using Filee.App.ViewModels;
using Filee.App.ViewModels.Pages;
using Filee.Core.Conversion;
using Filee.Core.Localization;
using Filee.Core.Settings;
using Filee.App.Views.Pages;
using SkiaSharp;

namespace Filee.App.Tests;

public class ToolsTests
{
    [Fact]
    public void Text_round_trips_through_every_offline_format()
    {
        const string input = "Été & café ☕\n<Winzlee> / \"你好\"";
        foreach (var format in Enum.GetValues<TextFormat>())
        {
            var encoded = TextEncodingTool.ConvertText(input, TextFormat.Text, format);
            Assert.Equal(input, TextEncodingTool.ConvertText(encoded, format, TextFormat.Text));
        }
    }

    [Fact]
    public void Base32_can_exchange_standard_values_and_bad_utf8_is_rejected()
    {
        Assert.Equal("MZXW6===", TextEncodingTool.ConvertText("foo", TextFormat.Text, TextFormat.Base32));
        Assert.Equal("foo", TextEncodingTool.ConvertText("mzxw6", TextFormat.Base32, TextFormat.Text));
        Assert.Throws<System.Text.DecoderFallbackException>(() =>
            TextEncodingTool.ConvertText("FF", TextFormat.Hex, TextFormat.Text));
    }

    [Fact]
    public void Qr_png_has_requested_dimensions_border_and_light_quiet_zone()
    {
        var png = QrCodePage.RenderQr("https://example.com", 512, 16, SKColors.Navy, SKColors.White, null);
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal(512, bitmap.Width);
        Assert.Equal(512, bitmap.Height);
        Assert.Equal(SKColors.Navy, bitmap.GetPixel(0, 0));
        Assert.Equal(SKColors.White, bitmap.GetPixel(16, 16));
    }

    [AvaloniaFact]
    public void Standalone_tools_show_numeric_values_and_encoding_choices()
    {
        TestServices.EnsureInitialized("fr");
        try
        {
            var encoding = new EncodingPage();
            Assert.Equal(11, encoding.FindControl<ComboBox>("TargetFormat")!.ItemCount);
            using var main = new MainWindowViewModel(AppHost.Services, AppHost.Get<ILocalizer>(),
                AppHost.Get<UpdateService>(), AppHost.Get<UserDataStore>());
            Assert.Contains(main.PrimaryItems, item => item.Key == "encoding");
            Assert.Contains(main.PrimaryItems, item => item.Key == "qr-code");
            main.Navigate("encoding");
            Assert.IsType<EncodingPageViewModel>(main.CurrentPage);
            main.Navigate("qr-code");
            Assert.IsType<QrCodePageViewModel>(main.CurrentPage);
            var window = new MainWindow { DataContext = main, Width = 900, Height = 720 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var qr = Assert.Single(window.GetVisualDescendants().OfType<QrCodePage>());
                var colour = qr.FindControl<TextBox>("QrForeground")!;
                AssertNumericField(qr.FindControl<TextBox>("QrSize")!, "512", colour);
                AssertNumericField(qr.FindControl<TextBox>("QrBorder")!, "0", colour);
            }
            finally { window.Close(); }
        }
        finally { TestServices.EnsureInitialized("en"); }
    }

    [AvaloniaFact]
    public void The_app_has_no_connect_service_or_translation_engine()
    {
        TestServices.EnsureInitialized();
        Assert.Null(AppHost.Services.GetService(typeof(FileeConnectService)));
        Assert.DoesNotContain(AppHost.Get<ConverterCatalog>().All, engine => engine.Id == "translator");
    }

    [AvaloniaFact]
    public void Reversing_a_conversion_swaps_formats_and_moves_the_result_to_the_input()
    {
        TestServices.EnsureInitialized("fr");
        var page = new EncodingPage();
        var input = page.FindControl<TextBox>("Input")!;
        var output = page.FindControl<TextBox>("Output")!;
        var source = page.FindControl<ComboBox>("SourceFormat")!;
        var target = page.FindControl<ComboBox>("TargetFormat")!;
        var convert = page.FindControl<Button>("ConvertButton")!;
        var reverse = page.FindControl<Button>("ReverseButton")!;

        input.Text = "A";
        convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("01000001", output.Text);
        reverse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal((1, 0), (source.SelectedIndex, target.SelectedIndex));
        Assert.Equal("01000001", input.Text);
        Assert.Equal("A", output.Text);
        input.Text = "01000010";
        convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("B", output.Text);
    }

    private static void AssertNumericField(TextBox field, string expected, TextBox colour)
    {
        Assert.Equal(expected, field.Text);
        Assert.Equal(colour.BorderThickness, field.BorderThickness);
        Assert.Equal(colour.Background, field.Background);
        Assert.True(field.Bounds.Width >= 70, $"Visible field width: {field.Bounds.Width}");
    }
}
