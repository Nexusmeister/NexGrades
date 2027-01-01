using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Extensions;
using NexGrades.App.Logging;
using NexGrades.App.Shell;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// The update notice of the real main window. No UI test can show it, because the app looks for updates only when it was
/// installed. The logical tree has the button even where no template shows it, so the test looks at the visual tree.
/// </summary>
public sealed class UpdateNoticeButtonTests
{
    private const string RestartButton = "Shell.UpdateNotice.Restart";

    [Fact]
    public void RestartButton_IsShown_WhenTheNoticeIsOpen() => WithNotice((window, notice) =>
    {
        window.ViewModel.UpdateNotice.IsOpen = true;
        Layout(notice);

        var button = Assert.Single(VisualDescendants(notice), IsRestartButton);
        Assert.True(button.ActualWidth > 0 && button.ActualHeight > 0, "The button has no size.");
    });

    [Fact]
    public void Notice_TakesNoSpace_WhenItIsClosed() => WithNotice((window, notice) =>
    {
        window.ViewModel.UpdateNotice.IsOpen = false;
        Layout(notice);

        Assert.Equal(default, notice.DesiredSize);
    });

    private static bool IsRestartButton(FrameworkElement element) =>
        string.Equals(AutomationProperties.GetAutomationId(element), RestartButton, StringComparison.Ordinal);

    private static void Layout(FrameworkElement notice)
    {
        notice.Measure(new Size(1000, 600));
        notice.Arrange(new Rect(notice.DesiredSize));
        notice.UpdateLayout();
    }

    /// <summary>Runs a test on the part of the real window that holds the notice: the child of the dialog shield.</summary>
    private static void WithNotice(Action<MainWindow, FrameworkElement> test) => SharedStaThread.Run(() =>
    {
        EnsureApplicationResources();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:sqlite"] = $"Data Source={Path.Combine(Path.GetTempPath(), $"nexgrades-notice-test-{Guid.NewGuid():N}.db")}",
        });
        using var logFolder = new TempFolder();
        builder.AddAppLogging(new AppDataPaths(logFolder.Path));
        builder.Services.AddShell().AddDomain().AddFeatures();
        builder.AddDatabase();
        using var host = builder.Build();

        // MainWindow.OnClosed shuts the process-wide Application down, so the window is never closed.
        var window = (MainWindow)host.Services.GetRequiredService<INavigationWindow>();
        DependencyObject part = Assert.Single(LogicalDescendants(window), IsRestartButton);
        while (LogicalTreeHelper.GetParent(part) is { } parent and not DialogShield)
        {
            part = parent;
        }

        test(window, Assert.IsAssignableFrom<FrameworkElement>(part));
    });

    private static IEnumerable<FrameworkElement> LogicalDescendants(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>().SelectMany(child => LogicalDescendants(child).Prepend(child));

    private static IEnumerable<FrameworkElement> VisualDescendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element)
            {
                yield return element;
            }

            foreach (var nested in VisualDescendants(child))
            {
                yield return nested;
            }
        }
    }

    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ThemesDictionary());
        application.Resources.MergedDictionaries.Add(new ControlsDictionary());
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
    }
}
