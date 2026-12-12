using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Filee.App.Services;
using Filee.App.ViewModels.Pages;
using Filee.Core.Localization;

namespace Filee.App.Views.Pages;

public partial class MaskingPage : UserControl
{
    private static readonly FilePickerFileType Images = new("PNG, JPEG, WebP, BMP, GIF, ICO")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.ico"]
    };
    private static readonly FilePickerFileType Png = new("PNG") { Patterns = ["*.png"] };
    private static ILocalizer Loc => AppHost.Get<ILocalizer>();

    public MaskingPage()
    {
        InitializeComponent();
        DragDrop.AddDragOverHandler(DropArea, (_, e) =>
        {
            e.DragEffects = DataContext is MaskingPageViewModel { Busy: false } && e.DataTransfer.Contains(DataFormat.File)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(DropArea, async (_, e) =>
        {
            e.Handled = true;
            if (DraggedFiles.Local(e.DataTransfer).FirstOrDefault(File.Exists) is { } path)
                await OpenAsync(path);
        });
    }

    private async void ChooseImage(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc["masking.open"], AllowMultiple = false, FileTypeFilter = [Images]
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path)
            await OpenAsync(path);
    }

    private async Task OpenAsync(string path)
    {
        if (DataContext is not MaskingPageViewModel vm || vm.Busy)
            return;
        if (vm.CanExport && TopLevel.GetTopLevel(this) is Window window &&
            !await AppHost.Get<WindowService>().ConfirmAsync(window, Loc["masking.replace"]))
            return;
        await vm.OpenAsync(path);
    }

    private async void Export(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MaskingPageViewModel { CanExport: true } vm || TopLevel.GetTopLevel(this) is not { } top)
            return;
        using var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc["masking.export"], SuggestedFileName = Path.GetFileNameWithoutExtension(vm.FileName) + "-winzlee.png",
            FileTypeChoices = [Png], DefaultExtension = "png", ShowOverwritePrompt = false
        });
        if (file?.TryGetLocalPath() is { } path)
            await vm.ExportAsync(path);
    }
}
