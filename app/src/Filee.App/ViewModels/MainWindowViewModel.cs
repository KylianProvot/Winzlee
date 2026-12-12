// Main (settings) window: left navigation + current page.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Filee.App.Services;
using Filee.App.ViewModels.Pages;
using Filee.Core.Localization;
using Filee.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Filee.App.ViewModels;

/// <summary>Navigation entry. <see cref="Title"/> follows the UI language.</summary>
public sealed partial class NavItem(string key, string titleKey, string iconKey, Type pageType) : ObservableObject
{
    public string Key { get; } = key;
    public string TitleKey { get; } = titleKey;
    public Geometry? Icon { get; } = Application.Current?.FindResource(iconKey) as Geometry;
    public Type PageType { get; } = pageType;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    private string _title = "";

    /// <summary>The navigation is collapsed to icons: the title is hidden and shown as a tooltip instead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip), nameof(ShowTitle))]
    private bool _collapsed;

    public bool ShowTitle => !Collapsed;

    /// <summary>The tooltip: the title while collapsed (no text is shown then), else none.</summary>
    public string? Tip => Collapsed ? Title : null;

    public void Refresh(ILocalizer loc) => Title = loc[TitleKey];
}

/// <summary>
/// One per main window (<see cref="WindowService.ShowMain"/>); disposed with it, which drops its subscriptions on the
/// long-lived services and the current page.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizer _loc;
    private readonly UserDataStore _store;
    private readonly ILogger _log;
    private readonly Func<Type, ObservableObject> _createPage;
    private MaskingPageViewModel? _masking;
    private bool _disposed;

    /// <summary>Width of the navigation with its titles, and collapsed to icons.</summary>
    private const double NavExpandedWidth = 226;
    private const double NavCollapsedWidth = 72;

    /// <summary>The repository, for the GitHub button above the version.</summary>
    public string RepositoryUrl => UpdateService.RepositoryUrl;

    public MainWindowViewModel(IServiceProvider services, ILocalizer loc, UpdateService updates)
        : this(services, loc, updates, services.GetRequiredService<UserDataStore>()) { }

    public MainWindowViewModel(IServiceProvider services, ILocalizer loc, UpdateService updates, UserDataStore store)
        : this(services, loc, updates, store, services.GetService<ILogger<MainWindowViewModel>>() ?? (ILogger)NullLogger.Instance,
            type => type == typeof(BatchRenamePageViewModel) ? services.GetRequiredService<BatchRenamePageViewModel>() : (ObservableObject)ActivatorUtilities.CreateInstance(services, type))
    {
    }

    /// <summary><paramref name="createPage"/> builds a page's view model from its type (tests pass one that throws).</summary>
    internal MainWindowViewModel(IServiceProvider services, ILocalizer loc, UpdateService updates, UserDataStore store,
        ILogger log, Func<Type, ObservableObject> createPage)
    {
        _loc = loc;
        _store = store;
        _log = log;
        _createPage = createPage;
        _isNavCollapsed = store.Settings.NavCollapsed;
        Updates = updates;
        updates.PropertyChanged += OnUpdatesChanged;
        RefreshVersionTexts();
        Items =
        [
            new("home", "nav.home", "Icon.Home", typeof(HomePageViewModel)),
            new("general", "nav.general", "Icon.Settings", typeof(GeneralPageViewModel)),
            new("triggers", "nav.triggers", "Icon.Keyboard", typeof(TriggersPageViewModel)),
            new("toolbar", "nav.toolbar", "Icon.Donut", typeof(ToolbarPageViewModel)),
            new("presets", "nav.presets", "Icon.Tune", typeof(PresetsPageViewModel)),
            new("rename", "nav.rename", "Icon.Pencil", typeof(BatchRenamePageViewModel)),
            new("encoding", "tools.encoding", "Icon.Tune", typeof(EncodingPageViewModel)),
            new("qr-code", "tools.qr", "Icon.QrCode", typeof(QrCodePageViewModel)),
            new("metadata", "preset.metadata", "Icon.Info", typeof(MetadataPageViewModel)),
            new("masking", "masking.title", "Icon.Crop", typeof(MaskingPageViewModel)),
            new("watch", "nav.watch", "Icon.Folder", typeof(WatchFoldersPageViewModel)),
            new("theme", "nav.theme", "Icon.Palette", typeof(ThemePageViewModel)),
            new("engines", "nav.engines", "Icon.Engine", typeof(EnginesPageViewModel)),
            new("about", "nav.about", "Icon.Info", typeof(AboutPageViewModel)),
        ];
        foreach (var item in Items)
        {
            item.Refresh(loc);
            item.Collapsed = _isNavCollapsed;
        }
        // Keep all routes for existing links/tests, but simplify visible navigation.
        PrimaryItems = Items.Where(i => i.Key is "home" or "triggers" or "toolbar" or "presets" or "rename" or "encoding" or "qr-code" or "metadata" or "masking").ToList();
        loc.LanguageChanged += OnLanguageChanged;
        _selectedItem = Items[0];
        _currentPage = CreatePage(Items[0]);
    }

    public IReadOnlyList<NavItem> Items { get; }
    public IReadOnlyList<NavItem> PrimaryItems { get; }

    public bool IsNavigationExpanded => !IsNavCollapsed;

    public NavItem? SelectedPrimaryItem
    {
        get => PrimaryItems.Contains(SelectedItem) ? SelectedItem : null;
        set
        {
            if (value is not null && SelectedItem != value)
                SelectedItem = value;
        }
    }

    public bool IsGeneralSelected => SelectedItem.Key == "general";
    public bool IsAboutSelected => SelectedItem.Key == "about";

    [RelayCommand]
    private void OpenGeneral() => Navigate("general");

    [RelayCommand]
    private void OpenAbout() => Navigate("about");

    /// <summary>The navigation shows only icons (with tooltips), as the user left it (<see cref="AppSettings.NavCollapsed"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NavWidth), nameof(NavToggleTip), nameof(IsNavigationExpanded))]
    private bool _isNavCollapsed;

    public double NavWidth => IsNavCollapsed ? NavCollapsedWidth : NavExpandedWidth;

    /// <summary>Tooltip and screen-reader name of the button that collapses or expands the navigation.</summary>
    public string NavToggleTip => _loc[IsNavCollapsed ? "nav.expand" : "nav.collapse"];

    [RelayCommand]
    private void ToggleNav() => IsNavCollapsed = !IsNavCollapsed;

    partial void OnIsNavCollapsedChanged(bool value)
    {
        foreach (var item in Items)
            item.Collapsed = value;
        _store.SaveNavCollapsed(value);
    }

    /// <summary>Update state for the bottom of the navigation (version, "update available" button).</summary>
    public UpdateService Updates { get; }

    [ObservableProperty] private NavItem _selectedItem;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageScroll))]
    private ObservableObject _currentPage;

    /// <summary>
    /// Pages scroll as a whole, except pages that fit the window height and scroll their own parts
    /// (<see cref="IFitsWindowHeight"/>, e.g. the presets list and editor).
    /// </summary>
    public ScrollBarVisibility PageScroll => CurrentPage is IFitsWindowHeight ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    [ObservableProperty] private string _versionText = "";
    [ObservableProperty] private string _updateText = "";
    [ObservableProperty] private string _updateTip = "";

    /// <summary>Downloads and runs the new installer (or opens the download page in a portable copy).</summary>
    [RelayCommand]
    private Task DownloadUpdate() => AppHost.Get<WindowService>().StartUpdateAsync(Updates);

    private void OnUpdatesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (UpdateTexts.Affects(e.PropertyName))
            RefreshVersionTexts();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var item in Items)
            item.Refresh(_loc);
        OnPropertyChanged(nameof(NavToggleTip));
        RefreshVersionTexts();
        _masking?.RefreshLanguage();
        CurrentPage = CreatePage(SelectedItem); // rebuild so code-generated labels update too
    }

    private void RefreshVersionTexts()
    {
        VersionText = _loc.Format("about.version", UpdateService.CurrentVersion);
        UpdateText = UpdateTexts.Short(Updates, _loc);
        var changes = UpdateTexts.Changes(Updates, _loc);
        UpdateTip = UpdateTexts.Status(Updates, _loc)
                    ?? $"{_loc[$"update.level.{Updates.Level}"]}{Environment.NewLine}{(changes.Length > 0 ? changes + Environment.NewLine : "")}{_loc[UpdateTexts.HowKey]}";
    }

    public void Navigate(string key)
    {
        var item = Items.FirstOrDefault(i => i.Key == key);
        if (item is not null)
            SelectedItem = item;
    }

    // Ordinary pages are recreated on every visit. The batch-renaming session is shared across
    // navigation and main windows so a running conversion is never cancelled by leaving the page.
    // A navigation list that loses its
    // selection keeps the open page (Choices.Restore).
    partial void OnSelectedItemChanged(NavItem? oldValue, NavItem newValue)
    {
        if (!Choices.Restore(oldValue, newValue, v => SelectedItem = v))
            CurrentPage = CreatePage(newValue);
        OnPropertyChanged(nameof(SelectedPrimaryItem));
        OnPropertyChanged(nameof(IsGeneralSelected));
        OnPropertyChanged(nameof(IsAboutSelected));
    }

    // Old pages may hold event subscriptions on long-lived services. The batch rename
    // view model is a singleton session: disposing it would cancel an active conversion.
    partial void OnCurrentPageChanged(ObservableObject? oldValue, ObservableObject newValue)
    {
        if (oldValue is not (BatchRenamePageViewModel or MaskingPageViewModel))
            (oldValue as IDisposable)?.Dispose();
    }

    private ObservableObject CreatePage(NavItem item)
    {
        try
        {
            if (item.PageType == typeof(MaskingPageViewModel))
                return _masking ??= (MaskingPageViewModel)_createPage(item.PageType);
            var page = _createPage(item.PageType);
            if (page is ToolbarPageViewModel toolbar)
                toolbar.CheckPaletteInBackground = true;
            return page;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not open the {Page} page", item.Key);
            return new ErrorPageViewModel(item.Title);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Updates.PropertyChanged -= OnUpdatesChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        _masking?.Dispose();
        if (CurrentPage is not (BatchRenamePageViewModel or MaskingPageViewModel))
            (CurrentPage as IDisposable)?.Dispose();
    }
}
