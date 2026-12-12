// Resolves a view for a view model by naming convention:
//   Filee.App.ViewModels.Pages.HomePageViewModel  →  Filee.App.Views.Pages.HomePage

using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using CommunityToolkit.Mvvm.ComponentModel;
using Filee.App.ViewModels.Pages;
using Filee.App.Views.Pages;
using Microsoft.Extensions.Logging;

namespace Filee.App;

public sealed class ViewLocator : IDataTemplate
{
    private readonly Dictionary<Type, Control> _mainPages = [];
    internal bool CacheMainPages { get; init; }
    /// <summary>Where a view that throws while it is built is reported; Filee's log unless a test sets one.</summary>
    internal ILogger? Log { get; init; }

    public Control? Build(object? data)
    {
        if (data is null)
            return null;
        var name = data.GetType().FullName!
            .Replace(".ViewModels.", ".Views.", StringComparison.Ordinal)
            .Replace("ViewModel", "", StringComparison.Ordinal);
        var type = data.GetType().Assembly.GetType(name);
        if (type is null)
            return new TextBlock { Text = "View not found: " + name };
        var cache = CacheMainPages && data is (HomePageViewModel or TriggersPageViewModel or ToolbarPageViewModel or PresetsPageViewModel);
        if (cache && _mainPages.TryGetValue(type, out var previous))
            return previous;
        try
        {
            var started = Stopwatch.GetTimestamp();
            var view = (Control)Activator.CreateInstance(type)!;
            var elapsed = Stopwatch.GetElapsedTime(started);
            if (elapsed.TotalMilliseconds >= 250)
                (Log ?? Program.Log).LogInformation("Creating {View} took {ElapsedMs:F0} ms", type.Name, elapsed.TotalMilliseconds);
            if (cache)
                _mainPages[type] = view;
            return view;
        }
        catch (Exception ex)
        {
            // Thrown from inside the content binding, this would be swallowed and leave the previous page on screen
            // with nothing in the log (#1327).
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            (Log ?? Program.Log).LogError(cause, "Could not build the {View} view", type.Name);
            return new ErrorPage { DataContext = new ErrorPageViewModel(null) };
        }
    }

    public bool Match(object? data) => data is ObservableObject && data.GetType().Name.EndsWith("PageViewModel", StringComparison.Ordinal);
}
