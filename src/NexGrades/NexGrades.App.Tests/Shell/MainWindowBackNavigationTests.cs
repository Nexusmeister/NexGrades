using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Core;
using NexGrades.App.Extensions;
using NexGrades.App.Logging;
using NexGrades.App.Shell;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Abstractions.Controls;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// The navigation contract of the real shell: the real <c>MainWindow</c> wires <see cref="PageNavigator"/> to its
/// navigation control, and every real page is its own <c>DataContext</c> (it exposes the view model as
/// <c>ViewModel</c>). These tests use the real window, so its <c>Navigated</c> handler is the one under test, not a
/// copy of it. Only the pages are test doubles.
/// </summary>
[Collection(NavigationParametersState.Name)]
public sealed class MainWindowBackNavigationTests
{
    [Fact]
    public void GoBack_RestoresParameter_WhenPageIsItsOwnDataContext()
    {
        SharedStaThread.Run(() =>
        {
            using var shell = new ShellHost();

            Assert.True(shell.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(shell.Navigator.NavigateWithHierarchy<SubPage>(7));
            shell.Received.Clear();

            Assert.True(shell.Navigation.GoBack());

            Assert.Equal<object?[]>([42], [.. shell.Received]);
        });
    }

    [Fact]
    public void GoBack_RestoresParameter_WhenNavigatingBackThroughNavigationService()
    {
        SharedStaThread.Run(() =>
        {
            using var shell = new ShellHost();

            Assert.True(shell.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(shell.Navigator.NavigateWithHierarchy<SubPage>(7));
            shell.Received.Clear();

            Assert.True(shell.Service.GoBack());

            Assert.Equal<object?[]>([42], [.. shell.Received]);
        });
    }

    [Fact]
    public void Navigate_IsCancelled_WhenCurrentSelfBoundPageRefusesLeaving()
    {
        SharedStaThread.Run(() =>
        {
            using var shell = new ShellHost();

            Assert.True(shell.Service.Navigate(typeof(DetailPage)));
            shell.Received.Clear();
            shell.AllowLeave = false;

            Assert.False(shell.Service.Navigate(typeof(SubPage)));

            Assert.Empty(shell.Received);
        });
    }

    [Fact]
    public void Navigate_Succeeds_WhenCurrentSelfBoundPageAllowsLeaving()
    {
        SharedStaThread.Run(() =>
        {
            using var shell = new ShellHost();

            Assert.True(shell.Service.Navigate(typeof(DetailPage)));
            shell.AllowLeave = true;
            shell.Received.Clear();

            Assert.True(shell.Service.Navigate(typeof(SubPage)));

            Assert.Single(shell.Received);
        });
    }

    private sealed class ShellHost : IDisposable
    {
        private readonly IHost _host;

        public ShellHost()
        {
            EnsureApplicationResources();

            var dbPath = Path.Combine(Path.GetTempPath(), $"nexgrades-shell-test-{Guid.NewGuid():N}.db");
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                EnvironmentName = Environments.Development,
            });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:sqlite"] = $"Data Source={dbPath}",
            });
            _logFolder = new TempFolder();
            builder.AddAppLogging(new AppDataPaths(_logFolder.Path));
            builder.Services.AddShell().AddDomain().AddFeatures();
            builder.AddDatabase();
            _host = builder.Build();

            // MainWindow.OnClosed shuts the process-wide Application down, so the window is never closed.
            var window = (MainWindow)_host.Services.GetRequiredService<INavigationWindow>();
            window.SetPageService(new Provider(Received, () => AllowLeave));

            Navigation = (GuardedNavigationView)window.GetNavigation();
            // The search box needs a loaded window for its popup; navigation does not depend on it.
            Navigation.AutoSuggestBox = null;
            Navigation.Width = 800;
            Navigation.Height = 600;
            Navigation.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
            Navigation.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
            Navigation.Measure(new Size(800, 600));
            Navigation.Arrange(new Rect(0, 0, 800, 600));
            Navigation.ApplyTemplate();
            Navigation.UpdateLayout();

            Service = _host.Services.GetRequiredService<INavigationService>();
            Navigator = _host.Services.GetRequiredService<PageNavigator>();
        }

        private readonly TempFolder _logFolder;

        public List<object?> Received { get; } = [];

        public bool AllowLeave { get; set; } = true;

        public GuardedNavigationView Navigation { get; }

        public INavigationService Service { get; }

        public PageNavigator Navigator { get; }

        public void Dispose()
        {
            Navigation.Guard = null;
            _host.Dispose();
            _logFolder.Dispose();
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

    private sealed class Provider(IList<object?> received, Func<bool> canLeave) : INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => pageType == typeof(DetailPage)
            ? new DetailPage(new RecordingViewModel(received, canLeave))
            : new SubPage(new RecordingViewModel2(received, canLeave));
    }

    public sealed class RecordingViewModel(IList<object?> received, Func<bool> canLeave) : ViewModel
    {
        public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) => Task.FromResult(canLeave());

        protected override Task OnNavigatedToAsync(object? parameter)
        {
            received.Add(parameter);

            return Task.CompletedTask;
        }
    }

    public sealed class RecordingViewModel2(IList<object?> received, Func<bool> canLeave) : ViewModel
    {
        public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) => Task.FromResult(canLeave());

        protected override Task OnNavigatedToAsync(object? parameter)
        {
            received.Add(parameter);

            return Task.CompletedTask;
        }
    }

    /// <summary>Binds itself as its own data context, like every real page.</summary>
    public sealed class DetailPage : Page, INavigableView<RecordingViewModel>
    {
        public DetailPage(RecordingViewModel viewModel)
        {
            ViewModel = viewModel;
            DataContext = this;
        }

        public RecordingViewModel ViewModel { get; }
    }

    /// <summary>Binds itself as its own data context, like every real page.</summary>
    public sealed class SubPage : Page, INavigableView<RecordingViewModel2>
    {
        public SubPage(RecordingViewModel2 viewModel)
        {
            ViewModel = viewModel;
            DataContext = this;
        }

        public RecordingViewModel2 ViewModel { get; }
    }
}
