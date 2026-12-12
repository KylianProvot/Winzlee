using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Filee.App.Services;
using Filee.App.ViewModels.Pages;
using Filee.Core.Localization;
using Filee.Core.Presets;

namespace Filee.App.Views.Pages;

public partial class MetadataPage : UserControl
{
    private Window? _owner;

    public MetadataPage()
    {
        InitializeComponent();
        DragDrop.AddDragOverHandler(DropArea, (_, e) =>
        {
            e.DragEffects = DraggedFiles.Local(e.DataTransfer).Any(File.Exists) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(DropArea, async (_, e) =>
        {
            e.Handled = true;
            if (DataContext is MetadataPageViewModel vm && DraggedFiles.Local(e.DataTransfer).FirstOrDefault(File.Exists) is { } path)
                await vm.OpenAsync(path);
        });
        AttachedToVisualTree += (_, _) =>
        {
            _owner = TopLevel.GetTopLevel(this) as Window;
            if (_owner is not null)
                _owner.Activated += Recheck;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_owner is not null)
                _owner.Activated -= Recheck;
            _owner = null;
        };
    }

    private async void ChooseFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MetadataPageViewModel vm || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = AppHost.Get<ILocalizer>()["metadata.inspect.choose"],
            AllowMultiple = false
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path)
            await vm.OpenAsync(path);
    }

    private async void Recheck(object? sender, EventArgs e)
    {
        if (DataContext is MetadataPageViewModel vm)
            await vm.RecheckAsync();
    }

    private void Modify(object? sender, RoutedEventArgs e) => OpenEditor(removeAll: false);
    private void Remove(object? sender, RoutedEventArgs e) => OpenEditor(removeAll: true);

    private void OpenEditor(bool removeAll)
    {
        if (DataContext is MetadataPageViewModel { FilePath: { } path, CanModify: true } vm && (!removeAll || vm.CanRemove))
            AppHost.Get<WindowService>().ShowMetadataWindow([path], BuiltInData.MetadataPresets().Single(), removeAll);
    }

    private void InstallExifTool(object? sender, RoutedEventArgs e) => AppHost.Get<WindowService>().ShowEngineSetup(["exiftool"]);
}
