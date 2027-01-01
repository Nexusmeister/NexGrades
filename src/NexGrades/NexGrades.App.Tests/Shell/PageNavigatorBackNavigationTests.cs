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
using Wpf.Ui.Controls;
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

    [Fact]
    public void GoBack_AllowsForwardNavigation_AfterNothingWasToGoBackTo()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.False(host.Service.GoBack());
            host.Received.Clear();

            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([7, 42], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_RestoresParameterOfLeftPage_AfterPlainNavigateInTheMiddle()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(1));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            Assert.True(host.Service.Navigate(typeof(DetailPage)));
            host.Received.Clear();

            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([7], [.. host.Received]);
        });
    }

    [Fact]
    public void TryGuardBack_RestoresParameter_WhenThePageAllowsLeaving()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();

            // The back button click handler is protected; this is the call it makes.
            Assert.True(host.Navigator.TryGuardBack(host.Navigation.GoBack));

            Assert.Equal<object?[]>([42], [.. host.Received]);
        });
    }

    [Fact]
    public void TryGuardBack_DoesNotNavigate_WhenThePageRefusesLeaving()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();
            host.AllowLeave = false;

            Assert.True(host.Navigator.TryGuardBack(host.Navigation.GoBack));

            Assert.Empty(host.Received);

            host.AllowLeave = true;
            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([42], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_KeepsHistory_WhenTheBackNavigationIsRefused()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            Assert.True(host.Navigator.NavigateWithHierarchy<DetailPage>(42));
            Assert.True(host.Navigator.NavigateWithHierarchy<SubPage>(7));
            host.Received.Clear();

            Assert.False(host.Navigator.GoBack(() => false));
            Assert.Empty(host.Received);

            Assert.True(host.Service.GoBack());

            Assert.Equal<object?[]>([42], [.. host.Received]);
        });
    }

    [Fact]
    public void GoBack_RestoresParametersOfTheMostRecentPages_WhenNavigatedBeyondTheHistoryCap()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();

            for (var i = 0; i < 60; i++)
            {
                Assert.True(i % 2 == 0
                    ? host.Navigator.NavigateWithHierarchy<DetailPage>(i)
                    : host.Navigator.NavigateWithHierarchy<SubPage>(i));
            }

            host.Received.Clear();

            for (var i = 0; i < 5; i++)
            {
                Assert.True(host.Service.GoBack());
            }

            Assert.Equal<object?[]>([58, 57, 56, 55, 54], [.. host.Received]);
        });
    }

    /// <summary>A sidebar page opened from another one, as the year-end reminder on the Home page does (#378).</summary>
    [Fact]
    public void Navigate_MarksOnlyTheOpenSidebarPage_AndKeepsTheBackHistory()
    {
        RunOnStaThread(() =>
        {
            using var host = new Host();
            var detail = new NavigationViewItem("Synthetic detail", typeof(DetailPage));
            var sub = new NavigationViewItem("Synthetic sub", typeof(SubPage));
            _ = host.Navigation.MenuItems.Add(detail);
            _ = host.Navigation.MenuItems.Add(sub);
            Assert.True(host.Service.Navigate(typeof(DetailPage)));

            Assert.True(host.Navigator.Navigate<SubPage>(7));
            AssertActive(sub);

            Assert.True(host.Service.GoBack());
            AssertActive(detail);

            Assert.True(host.Navigator.Navigate<SubPage>(8));
            Assert.True(host.Service.Navigate(typeof(DetailPage)));
            AssertActive(detail);

            host.Received.Clear();
            Assert.True(host.Service.GoBack());
            AssertActive(sub);
            Assert.Equal<object?[]>([8], [.. host.Received]);

            void AssertActive(NavigationViewItem expected) =>
                Assert.Equal((ReferenceEquals(expected, detail), ReferenceEquals(expected, sub)), (detail.IsActive, sub.IsActive));
        });
    }

    private static void RunOnStaThread(Action action) => SharedStaThread.Run(action);

    private sealed class Host : IDisposable
    {
        public Host()
        {
            // No top-level Window: measuring a Window asks Win32 for the window's min/max size, and WPF fail-fasts
            // when that is invalid (seen on a CI runner without a usable desktop). The control is laid out alone at a
            // fixed size, which is all the template needs.
            Navigation = new GuardedNavigationView { Width = 800, Height = 600 };
            Navigation.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
            Navigation.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
            Navigation.SetPageProviderService(new Provider(Received, () => AllowLeave));
            Navigation.Measure(new Size(800, 600));
            Navigation.Arrange(new Rect(0, 0, 800, 600));
            Navigation.ApplyTemplate();
            Navigation.UpdateLayout();

            Service = new NavigationService(new Provider(Received, () => AllowLeave));
            Service.SetNavigationControl(Navigation);

            // Runs the cleanup at once, like the shell does once the navigation callbacks have finished.
            Navigator = new PageNavigator(Service, NullLogger<PageNavigator>.Instance, _ => { });
            Navigation.Guard = Navigator;
            Navigation.Navigated += (_, args) => Navigator.OnNavigated(args.Page);
        }

        public List<object?> Received { get; } = [];

        public bool AllowLeave { get; set; } = true;

        public GuardedNavigationView Navigation { get; }

        public NavigationService Service { get; }

        public PageNavigator Navigator { get; }

        public void Dispose() => Navigation.Guard = null;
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

    public sealed class DetailPage : Page, INavigableView<RecordingViewModel>
    {
        public DetailPage(RecordingViewModel viewModel)
        {
            ViewModel = viewModel;
            DataContext = this;
        }

        public RecordingViewModel ViewModel { get; }
    }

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
