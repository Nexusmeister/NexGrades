using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Shell;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Abstractions.Controls;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// The navigation contract of a detail page that is left and returned to: the WPF-UI journal re-creates a transient
/// page from its type alone, so <see cref="PageNavigator"/> must hand the page its parameter again on back. Runs
/// against the real <see cref="GuardedNavigationView"/> and navigation service.
/// </summary>
[Collection(NavigationParametersState.Name)]
public sealed class PageNavigatorBackNavigationTests
{
    [Fact]
    public void GoBack_RestoresParameter_WhenNavigatingBackThroughNavigationService()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();

            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([42], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_RestoresParameter_WhenNavigatingBackThroughTheControl()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();

            Assert.True(host.Navigation.GoBack());

            Assert.Equal<object?[]>([42], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_RestoresEachParameter_ThroughSeveralLevels()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(1));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(2));
            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(3));
            host.Received.Clear();

            Assert.True(host.Service.GoBack());
            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([2, 1], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_OpensPageWithoutParameter_WhenItWasOpenedWithout()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>());
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();

            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([null], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_ReturnsFalse_WhenThereIsNothingToGoBackTo()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));

            Assert.False(host.Service.GoBack());
        });
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private sealed class Host : IDisposable
    {
        private readonly Window _window;

        public Host()
        {
            _window = new Window { Width = 800, Height = 600 };
            _window.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
            _window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });

            Navigation = new GuardedNavigationView();
            Navigation.SetPageProviderService(new Provider(Received));
            _window.Content = Navigation;
            _window.Show();
            _window.Measure(new Size(800, 600));
            _window.Arrange(new Rect(0, 0, 800, 600));
            _window.ApplyTemplate();
            _window.UpdateLayout();

            Service = new NavigationService(new Provider(Received));
            Service.SetNavigationControl(Navigation);

            // Runs the cleanup at once, like the shell does once the navigation callbacks have finished.
            Navigator = new PageNavigator(Service, NullLogger<PageNavigator>.Instance, _ => { });
            Navigation.Guard = Navigator;
            Navigation.Navigated += (_, args) => Navigator.SetCurrent((args.Page as FrameworkElement)?.DataContext as ViewModel);
        }

        public List<object?> Received { get; } = [];

        public GuardedNavigationView Navigation { get; }

        public NavigationService Service { get; }

        public PageNavigator Navigator { get; }

        public void Dispose() => _window.Close();
    }

    private sealed class Provider(IList<object?> received) : INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => pageType == typeof(DetailPage)
            ? new DetailPage(new RecordingViewModel(received))
            : new SubPage(new RecordingViewModel2(received));
    }

    public sealed class RecordingViewModel(IList<object?> received) : ViewModel
    {
        protected override Task OnNavigatedToAsync(object? parameter)
        {
            received.Add(parameter);

            return Task.CompletedTask;
        }
    }

    public sealed class RecordingViewModel2(IList<object?> received) : ViewModel
    {
        protected override Task OnNavigatedToAsync(object? parameter)
        {
            received.Add(parameter);

            return Task.CompletedTask;
        }
    }

    public sealed class DetailPage : Page, INavigableView<RecordingViewModel>
    {
        public DetailPage(RecordingViewModel viewModel)
        {
            ViewModel = viewModel;
            DataContext = viewModel;
        }

        public RecordingViewModel ViewModel { get; }
    }

    public sealed class SubPage : Page, INavigableView<RecordingViewModel2>
    {
        public SubPage(RecordingViewModel2 viewModel)
        {
            ViewModel = viewModel;
            DataContext = viewModel;
        }

        public RecordingViewModel2 ViewModel { get; }
    }
}
