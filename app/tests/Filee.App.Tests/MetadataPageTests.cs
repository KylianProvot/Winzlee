using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Filee.App.Services;
using Filee.App.ViewModels;
using Filee.App.ViewModels.Pages;
using Filee.App.Views;
using Filee.App.Views.Pages;
using Filee.Core.Localization;
using Filee.Core.Presets;
using Filee.Core.Settings;
using Filee.Engines.Metadata;
using SkiaSharp;

namespace Filee.App.Tests;

public class MetadataPageTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_png_shows_local_file_facts_and_embedded_generation_fields_when_available(bool available)
    {
        TestServices.EnsureInitialized("fr");
        var loc = AppHost.Get<ILocalizer>();
        var folder = Directory.CreateTempSubdirectory("winzlee-inspection-");
        var path = Path.Combine(folder.FullName, "photo.png");
        try
        {
            using (var bitmap = new SKBitmap(32, 24))
            using (var image = SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
                File.WriteAllBytes(path, data.ToArray());
            using var vm = new MetadataPageViewModel(loc, new MetadataEngines
            {
                Locate = () => available ? "exiftool" : null,
                NeedsPerl = _ => false,
                Read = (_, _, _) => Task.FromResult<IReadOnlyList<MetadataField>>(
                    [new("PNG", "PNG", "Prompt", "Une montagne", false),
                     new("EXIF", "IFD0", "Model", "Appareil de test", true)])
            });
            await vm.OpenAsync(path);
            Assert.Contains(vm.Rows, row => row.Value == "32 × 24 px");
            Assert.Equal(available, vm.CanModify);
            Assert.Equal(available, vm.CanRemove);
            Assert.Equal(!available, vm.NeedsExifTool);
            if (available)
            {
                vm.SearchText = "montagne";
                var match = Assert.Single(vm.Rows);
                Assert.Contains(loc["metadata.inspect.generation"], match.Group);
            }
        }
        finally
        {
            File.Delete(path);
            folder.Delete();
            TestServices.EnsureInitialized("en");
        }
    }

    [AvaloniaFact]
    public async Task The_inspector_searches_past_the_previous_three_thousand_field_limit()
    {
        TestServices.EnsureInitialized();
        var path = Path.GetTempFileName();
        var fields = Enumerable.Range(0, 5_000)
            .Select(i => new MetadataField("XMP", "XMP", $"Field{i}", $"Value{i}", false)).ToArray();
        using var vm = new MetadataPageViewModel(AppHost.Get<ILocalizer>(), new MetadataEngines
        {
            Locate = () => "exiftool",
            NeedsPerl = _ => false,
            Read = (_, _, _) => Task.FromResult<IReadOnlyList<MetadataField>>(fields)
        });
        try
        {
            await vm.OpenAsync(path);
            vm.SearchText = "Value4999";
            Assert.Equal("Value4999", Assert.Single(vm.Rows).Value);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void The_metadata_inspector_has_a_sidebar_entry_and_loads_in_the_main_window()
    {
        TestServices.EnsureInitialized("fr");
        using var main = new MainWindowViewModel(AppHost.Services, AppHost.Get<ILocalizer>(),
            AppHost.Get<UpdateService>(), AppHost.Get<UserDataStore>());
        Assert.Contains(main.PrimaryItems, item => item.Key == "metadata");
        main.Navigate("metadata");
        var window = new MainWindow { DataContext = main, Width = 900, Height = 720 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var tab = Assert.Single(window.GetVisualDescendants().OfType<MetadataPage>());
            Assert.NotNull(tab.FindControl<Border>("DropArea"));
        }
        finally
        {
            window.Close();
            TestServices.EnsureInitialized("en");
        }
    }

    [AvaloniaFact]
    public async Task Remove_previews_a_metadata_only_change_before_saving_a_copy()
    {
        TestServices.EnsureInitialized();
        var path = Path.Combine(Path.GetTempPath(), "winzlee-metadata-preview.png");
        var exports = new List<Preset>();
        using var vm = new MetadataViewModel([path], BuiltInData.MetadataPresets().Single(),
            AppHost.Get<ILocalizer>(), AppHost.Get<UserDataStore>(),
            new MetadataEngines
            {
                Locate = () => "exiftool",
                NeedsPerl = _ => false,
                Read = (_, _, _) => Task.FromResult<IReadOnlyList<MetadataField>>(
                    [new("PNG", "PNG", "Title", "Exemple", true)])
            }, (_, preset) => exports.Add(preset), prepareRemoval: true);
        for (var attempt = 0; vm.IsBusy && attempt < 100; attempt++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Empty(exports);
        Assert.True(vm.RemovesAll);
        Assert.False(vm.ReplaceOriginal);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Single(exports);
    }
}
