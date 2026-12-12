using System.Buffers.Binary;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Filee.App.Services;
using Filee.Core.Formats;
using Filee.Core.Localization;
using Filee.Engines.Metadata;
using Microsoft.Extensions.Logging;

namespace Filee.App.ViewModels.Pages;

public sealed record MetadataInspectionRow(string Group, string Name, string Value);

public sealed partial class MetadataPageViewModel : ObservableObject, IDisposable
{
    private static readonly HashSet<string> GenerationFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Prompt", "NegativePrompt", "Parameters", "Workflow", "GenerationData", "GenerationParameters", "GenerationSettings"
    };

    private readonly ILocalizer _loc;
    private readonly MetadataEngines _engines;
    private readonly ILogger<MetadataPageViewModel>? _log;
    private CancellationTokenSource? _reading;
    private IReadOnlyList<MetadataInspectionRow> _all = [];
    private bool _disposed;

    public MetadataPageViewModel(ILocalizer loc, ILogger<MetadataPageViewModel> log)
        : this(loc, new MetadataEngines { Read = ExifTool.ReadInspectionAsync }, log) { }

    internal MetadataPageViewModel(ILocalizer loc, MetadataEngines engines, ILogger<MetadataPageViewModel>? log = null)
    {
        _loc = loc;
        _engines = engines;
        _log = log;
    }

    [ObservableProperty] private string? _filePath;
    [ObservableProperty] private string _fileName = "";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isReading;
    [ObservableProperty] private bool _needsExifTool;
    [ObservableProperty] private bool _canModify;
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private IReadOnlyList<MetadataInspectionRow> _rows = [];

    public async Task OpenAsync(string path)
    {
        if (_disposed)
            return;
        _reading?.Cancel();
        using var request = new CancellationTokenSource();
        _reading = request;
        FilePath = path;
        FileName = Path.GetFileName(path);
        IsReading = true;
        Status = _loc["metadata.inspect.reading"];
        NeedsExifTool = CanModify = CanRemove = false;
        _all = [];
        SearchText = "";
        ApplySearch();

        try
        {
            var basic = await Task.Run(() => FileRows(path), request.Token);
            request.Token.ThrowIfCancellationRequested();
            _all = basic;
            ApplySearch();

            var engine = await Task.Run(_engines.Locate, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (engine is null)
            {
                NeedsExifTool = true;
                Status = _loc["metadata.inspect.basic_only"];
                return;
            }
            if (_engines.NeedsPerl(engine))
            {
                Status = _loc["metadata.needs_perl"];
                return;
            }

            var fields = await _engines.Read(engine, path, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var generationGroup = _loc["metadata.inspect.generation"];
            var (rows, limited) = await Task.Run(() => InspectionRows(fields, generationGroup, request.Token), request.Token);
            if (request.IsCancellationRequested)
                return;
            _all = [.. basic, .. rows];
            ApplySearch();
            CanModify = ExifTool.WritesFile(path) && WindowService.MetadataReadable(FormatRegistry.Detect(path));
            CanRemove = CanModify && ExifTool.RemovesEverythingFrom(path) && !ExifTool.HoldsMore(fields);
            Status = _loc[limited ? "metadata.inspect.limited" : CanModify ? "metadata.inspect.copy" : "metadata.inspect.read_only"];
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            if (request.IsCancellationRequested)
                return;
            _log?.LogInformation(ex, "Could not inspect metadata for {Name}", FileName);
            Status = _loc["metadata.unreadable"];
        }
        finally
        {
            if (ReferenceEquals(_reading, request))
            {
                _reading = null;
                IsReading = false;
            }
        }
    }

    public Task RecheckAsync() => NeedsExifTool && !IsReading && FilePath is { } path && _engines.Locate() is not null
        ? OpenAsync(path)
        : Task.CompletedTask;

    partial void OnSearchTextChanged(string value) => ApplySearch();

    private void ApplySearch()
    {
        var term = SearchText.Trim();
        Rows = term.Length == 0 ? _all : _all.Where(row =>
            row.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            row.Group.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            row.Value.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private IReadOnlyList<MetadataInspectionRow> FileRows(string path)
    {
        var info = new FileInfo(path);
        var group = _loc["metadata.inspect.file"];
        var rows = new List<MetadataInspectionRow>
        {
            new(group, _loc["metadata.inspect.name"], info.Name),
            new(group, _loc["metadata.inspect.path"], info.FullName),
            new(group, _loc["metadata.inspect.bytes"], _loc.Format("metadata.inspect.byte_count", info.Length)),
            new(group, _loc["metadata.inspect.created"], info.CreationTime.ToString("G", CultureInfo.CurrentCulture)),
            new(group, _loc["metadata.inspect.modified"], info.LastWriteTime.ToString("G", CultureInfo.CurrentCulture))
        };
        if (info.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = info.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[24];
            ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
            if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
                header[..8].SequenceEqual(signature) && header[12..16].SequenceEqual("IHDR"u8))
            {
                var width = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
                var height = BinaryPrimitives.ReadUInt32BigEndian(header[20..24]);
                rows.Add(new(group, _loc["metadata.inspect.dimensions"], $"{width} × {height} px"));
            }
        }
        return rows;
    }

    private static (IReadOnlyList<MetadataInspectionRow> Rows, bool Limited) InspectionRows(
        IReadOnlyList<MetadataField> fields, string generationGroup, CancellationToken cancellationToken)
    {
        var rows = new List<MetadataInspectionRow>();
        var remaining = 4_000_000;
        var limited = false;
        foreach (var field in fields)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rows.Count == 100_000 || remaining <= 0)
                return (rows, true);
            if (field.Tag.Length > MetadataViewModel.LongestName || field.Group.Length > MetadataViewModel.LongestName)
            {
                limited = true;
                continue;
            }
            var generation = (field.Family == "PNG" || field.Family == "XMP") && GenerationFields.Contains(field.Tag);
            var group = generation ? $"{generationGroup} · {field.Group}" : field.Group;
            var label = MetadataViewModel.LabelOf(field.Tag);
            remaining -= group.Length + label.Length;
            if (remaining <= 0)
                return (rows, true);
            var value = field.Value;
            var max = Math.Min(remaining, 32 * 1024);
            if (value.Length > max)
            {
                value = string.Concat(value.AsSpan(0, max - 1), "…");
                limited = true;
            }
            remaining -= value.Length;
            rows.Add(new(group, label, value));
        }
        return (rows, limited);
    }

    public void Dispose()
    {
        _disposed = true;
        _reading?.Cancel();
    }
}
