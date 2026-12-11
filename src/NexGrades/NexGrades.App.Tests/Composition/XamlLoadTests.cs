using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Extensions;
using NexGrades.App.Features.Home;
using NexGrades.App.Features.Settings;
using NexGrades.App.Features.Students;
using NexGrades.App.Logging;
using NexGrades.App.Shell;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Abstractions.Controls;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Composition;

/// <summary>
/// Guards against XAML that compiles but throws a <see cref="System.Windows.Markup.XamlParseException"/> when
/// the view is loaded (for example a <c>DynamicResource</c> on <c>BasedOn</c>). The DI tests never run
/// <c>InitializeComponent</c> for the dialogs and controls, and a build does not validate resource references,
/// so each view is created here on an STA thread with the WPF-UI theme merged, as App.xaml does.
/// </summary>
[Collection(SharedTelemetryState.Name)]
public class XamlLoadTests
{
    private static readonly Type[] _otherViews =
    [
        typeof(HomePage),
        typeof(MainWindow),
        typeof(YearLockBar),
        typeof(UnlockYearDialog),
        typeof(ExportNotesDialog),
        typeof(SelectItemsDialog),
        typeof(ResetDatabaseDialog),
    ];

    // The UI languages: a {loc:Text} key missing from a resource or a throwing markup extension fails in either.
    private static readonly string[] _cultures = ["en-US", "de-DE"];

    public static TheoryData<string, string> ViewNames()
    {
        var data = new TheoryData<string, string>();
        foreach (var type in FindViewTypes())
        {
            foreach (var culture in _cultures)
            {
                data.Add(type.Name, culture);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ViewNames))]
    public void InitializeComponent_LoadsXaml_ForView(string viewName, string cultureName)
    {
        var viewType = FindViewTypes().Single(t => t.Name == viewName);
        var culture = CultureInfo.GetCultureInfo(cultureName);

        SharedStaThread.Run(() =>
        {
            var thread = Thread.CurrentThread;
            var previousUiCulture = thread.CurrentUICulture;
            var previousCulture = thread.CurrentCulture;
            thread.CurrentUICulture = culture;
            thread.CurrentCulture = culture;
            try
            {
                LoadView(viewType);
            }
            finally
            {
                thread.CurrentUICulture = previousUiCulture;
                thread.CurrentCulture = previousCulture;
            }
        });
    }

    public static TheoryData<string> PageNames()
    {
        var data = new TheoryData<string>();
        foreach (var type in FindViewTypes().Where(t => typeof(System.Windows.Controls.Page).IsAssignableFrom(t)))
        {
            data.Add(type.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PageNames))]
    public void ViewModelOf_ReturnsPageViewModel_ForEveryPage(string pageName)
    {
        var pageType = FindViewTypes().Single(t => t.Name == pageName);

        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();

            var dbPath = Path.Combine(Path.GetTempPath(), $"nexgrades-vm-test-{Guid.NewGuid():N}.db");
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                EnvironmentName = Environments.Development,
            });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:sqlite"] = $"Data Source={dbPath}",
            });
            using var logFolder = new TempFolder();
            builder.AddAppLogging(new AppDataPaths(logFolder.Path));
            builder.Services.AddShell().AddDomain().AddFeatures();
            builder.AddDatabase();

            using var host = builder.Build();

            var page = host.Services.GetRequiredService(pageType);
            var expected = pageType == typeof(HomePage)
                ? ((FrameworkElement)page).DataContext
                : pageType.GetProperty("ViewModel")!.GetValue(page);

            Assert.IsAssignableFrom<NexGrades.App.Core.ViewModel>(expected);
            Assert.Same(expected, NexGrades.App.Core.PageNavigator.ViewModelOf(page));
        });
    }

    private static void LoadView(Type viewType)
    {
        EnsureApplicationResources();

        var dbPath = Path.Combine(Path.GetTempPath(), $"nexgrades-xaml-test-{Guid.NewGuid():N}.db");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:sqlite"] = $"Data Source={dbPath}",
        });
        using var logFolder = new TempFolder();
        builder.AddAppLogging(new AppDataPaths(logFolder.Path));
        builder.Services.AddShell().AddDomain().AddFeatures();
        builder.AddDatabase();

        using var host = builder.Build();

        var view = CreateView(host.Services, viewType);
        try
        {
            Assert.NotNull(view);
            RealizeResources(view);
        }
        finally
        {
            // MainWindow.OnClosed calls Application.Current.Shutdown(), which flags the process-wide Application as
            // shutting down for good: later tests then fail to load any XAML resource or create a WPF-UI control. The
            // window was never shown, so leaving it unclosed leaks nothing.
            if (view is Window window && view is not MainWindow)
            {
                window.Close();
            }
        }
    }

    /// <summary>
    /// Resources declared in XAML are parsed lazily, on first lookup. Reading every value forces the parse, so a
    /// bad resource (such as a <c>DynamicResource</c> on <c>BasedOn</c>) fails here even if nothing uses it yet.
    /// </summary>
    private static void RealizeResources(object view)
    {
        if (view is FrameworkElement element)
        {
            RealizeDictionary(element.Resources);
        }

        if (view is DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<object>())
            {
                RealizeResources(child);
            }
        }
    }

    private static void RealizeDictionary(ResourceDictionary dictionary)
    {
        foreach (var key in dictionary.Keys)
        {
            _ = dictionary[key];
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            RealizeDictionary(merged);
        }
    }

    private static Type[] FindViewTypes()
    {
        var pages = typeof(App).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true } && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INavigableView<>)));

        return [.. pages.Concat(_otherViews).Distinct().OrderBy(t => t.Name, StringComparer.Ordinal)];
    }

    private static object CreateView(IServiceProvider services, Type viewType)
    {
        if (viewType == typeof(MainWindow))
        {
            return services.GetRequiredService<Wpf.Ui.INavigationWindow>();
        }

        if (viewType == typeof(YearLockBar))
        {
            return new YearLockBar();
        }

        if (viewType == typeof(UnlockYearDialog))
        {
            return new UnlockYearDialog(new ContentDialogHost(), new UnlockYearDialogViewModel("test", new TestClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local))));
        }

        if (viewType == typeof(ExportNotesDialog))
        {
            return new ExportNotesDialog(new ContentDialogHost(), new ExportNotesDialogViewModel(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        }

        if (viewType == typeof(ResetDatabaseDialog))
        {
            return new ResetDatabaseDialog(new ContentDialogHost(), new ResetDatabaseDialogViewModel());
        }

        if (viewType == typeof(SelectItemsDialog))
        {
            return new SelectItemsDialog(
                new ContentDialogHost(),
                new SelectItemsDialogViewModel(new SelectItemsRequest("Title", "Description", "Confirm", "Items", [new SelectableItemOption(1, "Item one")])));
        }

        return services.GetRequiredService(viewType);
    }

    /// <summary>Gives views an <see cref="Application"/> with the theme and control dictionaries App.xaml merges.</summary>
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
