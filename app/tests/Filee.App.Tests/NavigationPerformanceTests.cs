using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Filee.App.Services;
using Filee.App.ViewModels;
using Filee.App.Views;
using Filee.App.Views.Pages;
using Filee.Core.Localization;

namespace Filee.App.Tests;

public class NavigationPerformanceTests
{
    [AvaloniaFact]
    public void The_first_four_pages_open_on_first_visit_and_when_revisited()
    {
        TestServices.EnsureInitialized("fr");
        using var vm = new MainWindowViewModel(AppHost.Services, AppHost.Get<ILocalizer>(), AppHost.Get<UpdateService>());
        var window = new MainWindow { DataContext = vm, Width = 1120, Height = 780 };
        try
        {
            window.Show();
            RenderTests.Pump();
            var pages = new[]
            {
                ("triggers", typeof(TriggersPage)), ("toolbar", typeof(ToolbarPage)),
                ("presets", typeof(PresetsPage)), ("home", typeof(HomePage))
            };
            for (var visit = 1; visit <= 3; visit++)
            {
                foreach (var (key, type) in pages)
                {
                    var start = Stopwatch.GetTimestamp();
                    vm.Navigate(key);
                    var binding = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    window.UpdateLayout();
                    var layout = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    RenderTests.Pump();
                    var settled = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    Assert.Single(window.GetVisualDescendants(), child => child.GetType() == type);
                    TestContext.Current.TestOutputHelper?.WriteLine(
                        $"{visit} {key}: navigation {binding:F1} ms, layout {layout:F1} ms, settled {settled:F1} ms");
                }
            }
        }
        finally
        {
            window.Close();
        }
    }
}
