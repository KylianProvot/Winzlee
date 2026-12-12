using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Filee.App.Services;
using Filee.Core.Localization;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Filee.App.ViewModels.Pages;

public sealed partial class MaskingPageViewModel(ILocalizer loc, ILogger<MaskingPageViewModel> log) : ObservableObject, IDisposable
{
    private readonly Stack<MaskRegion[]> _undo = new();
    private readonly Stack<MaskRegion[]> _redo = new();
    private MaskRegion[] _regions = [];
    private MaskImage? _image;
    private bool _disposed;
    private bool _rendering;
    private int _revision;
    private int _renderedRevision;
    private int _import;
    private CancellationTokenSource? _loading;

    [ObservableProperty] private Bitmap? _preview;
    [ObservableProperty] private string _fileName = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _selectMode;
    [ObservableProperty] private MaskTool _tool = MaskTool.Rectangle;
    [ObservableProperty] private int _strength = 100;
    [ObservableProperty] private Color _ink = Colors.Black;
    [ObservableProperty] private int _selected = -1;

    public bool HasImage => _image is not null;
    public bool HasSelection => Selected >= 0 && Selected < _regions.Length;
    public bool CanEdit => HasImage && !Busy;
    public bool CanExport => CanEdit && _regions.Length != 0;
    public bool CanUndo => CanEdit && _undo.Count != 0;
    public bool CanRedo => CanEdit && _redo.Count != 0;
    public bool UsesColor => Tool is MaskTool.Rectangle or MaskTool.Scribble;
    public IReadOnlyList<Choice<MaskTool>> ToolChoices =>
        Enum.GetValues<MaskTool>().Select(tool => new Choice<MaskTool>(tool, loc[$"masking.{tool}"])).ToArray();
    public string StrengthLabel => loc[Tool switch
    {
        MaskTool.Rectangle => "masking.opacity",
        MaskTool.Pixelate => "masking.block_size",
        MaskTool.Scribble => "masking.stroke_width",
        _ => "masking.blur_strength"
    }];
    internal IReadOnlyList<MaskRegion> Regions => _regions;
    internal int Width => _image?.Width ?? 0;
    internal int Height => _image?.Height ?? 0;
    internal event Action? CanvasChanged;

    partial void OnToolChanged(MaskTool value)
    {
        Strength = value == MaskTool.Rectangle ? 100 : 35;
        OnPropertyChanged(nameof(StrengthLabel));
        OnPropertyChanged(nameof(UsesColor));
    }

    partial void OnSelectedChanged(int value)
    {
        if (HasSelection)
        {
            var region = _regions[value];
            Tool = region.Tool;
            Strength = region.Strength;
            Ink = Color.FromRgb(region.Color.Red, region.Color.Green, region.Color.Blue);
        }
        OnPropertyChanged(nameof(HasSelection));
        CanvasChanged?.Invoke();
    }

    partial void OnBusyChanged(bool value) => RefreshButtons();

    partial void OnSelectModeChanged(bool value)
    {
        if (!value)
            Selected = -1;
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(ToolChoices));
        OnPropertyChanged(nameof(StrengthLabel));
    }

    internal async Task OpenAsync(string path)
    {
        if (_disposed || Busy)
            return;
        using var request = new CancellationTokenSource();
        _loading = request;
        Busy = true;
        Status = loc["masking.loading"];
        try
        {
            var image = await Task.Run(() => ImageMasker.Load(path, request.Token), request.Token);
            if (_disposed)
                return;
            _import++;
            _image = image;
            _undo.Clear();
            _redo.Clear();
            _regions = [];
            _renderedRevision = ++_revision;
            SelectMode = false;
            Selected = -1;
            FileName = Path.GetFileName(path);
            SetPreview(image.Preview);
            OnPropertyChanged(nameof(HasImage));
            CanvasChanged?.Invoke();
            Status = "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            log.LogWarning(ex, "Unable to open image for masking");
            if (!_disposed)
                Status = loc["masking.open_error"];
        }
        finally
        {
            _loading = null;
            Busy = false;
        }
    }

    internal async Task ExportAsync(string path)
    {
        if (_disposed || !CanExport || _image is not { } image)
            return;
        var regions = _regions;
        Busy = true;
        Status = loc["masking.exporting"];
        try
        {
            await Task.Run(() => ImageMasker.SaveCopy(path, ImageMasker.Render(image, regions, preview: false, CancellationToken.None)));
            if (!_disposed)
                Status = loc.Format("masking.saved", Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            log.LogWarning(ex, "Unable to export masked image");
            if (!_disposed)
                Status = loc["masking.save_error"];
        }
        finally
        {
            Busy = false;
        }
    }

    internal void Add(SKPoint[] points)
    {
        if (!CanEdit || points.Length == 0)
            return;
        var region = new MaskRegion(Tool, points, Math.Clamp(Strength, 1, 100), MaskColor());
        if (Tool != MaskTool.Scribble && (region.Bounds.Width < 1 || region.Bounds.Height < 1))
            return;
        Commit([.. _regions, region], -1);
    }

    internal void MoveOrResize(MaskRegion changed)
    {
        if (CanEdit && HasSelection && !changed.Points.SequenceEqual(_regions[Selected].Points))
            ReplaceSelected(changed);
    }

    [RelayCommand]
    private void Apply()
    {
        if (!CanEdit || !HasSelection)
            return;
        var original = _regions[Selected];
        var changed = original with { Strength = Math.Clamp(Strength, 1, 100), Color = MaskColor() };
        if (Tool == original.Tool && changed != original)
            ReplaceSelected(changed);
    }

    [RelayCommand]
    private void Remove()
    {
        if (CanEdit && HasSelection)
            Commit(_regions.Where((_, i) => i != Selected).ToArray(), -1);
    }

    [RelayCommand]
    private void Undo()
    {
        if (!CanUndo)
            return;
        _redo.Push(_regions);
        ShowRegions(_undo.Pop(), -1);
    }

    [RelayCommand]
    private void Redo()
    {
        if (!CanRedo)
            return;
        _undo.Push(_regions);
        ShowRegions(_redo.Pop(), -1);
    }

    private SKColor MaskColor() => new(Ink.R, Ink.G, Ink.B);

    private void ReplaceSelected(MaskRegion region)
    {
        var regions = (MaskRegion[])_regions.Clone();
        regions[Selected] = region;
        Commit(regions, Selected);
    }

    private void Commit(MaskRegion[] regions, int selection)
    {
        _undo.Push(_regions);
        _redo.Clear();
        ShowRegions(regions, selection);
    }

    private void ShowRegions(MaskRegion[] regions, int selection)
    {
        _regions = regions;
        Selected = selection;
        RefreshButtons();
        CanvasChanged?.Invoke();
        _revision++;
        if (!_rendering)
            _ = RenderPreviewAsync();
    }

    private async Task RenderPreviewAsync()
    {
        _rendering = true;
        try
        {
            while (!_disposed && _renderedRevision != _revision && _image is { } image)
            {
                var revision = _revision;
                var import = _import;
                var regions = _regions;
                var bytes = regions.Length == 0 ? image.Preview
                    : await Task.Run(() => ImageMasker.Render(image, regions, preview: true, CancellationToken.None));
                if (!_disposed && import == _import && revision == _revision)
                {
                    SetPreview(bytes);
                    _renderedRevision = revision;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            log.LogWarning(ex, "Unable to render masked preview");
            if (!_disposed)
                Status = loc["masking.preview_error"];
        }
        finally
        {
            _rendering = false;
        }
    }

    private void SetPreview(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var old = Preview;
        Preview = new Bitmap(stream);
        old?.Dispose();
        CanvasChanged?.Invoke();
    }

    private void RefreshButtons()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void Dispose()
    {
        _disposed = true;
        _loading?.Cancel();
        _image = null;
        var old = Preview;
        Preview = null;
        old?.Dispose();
    }
}
