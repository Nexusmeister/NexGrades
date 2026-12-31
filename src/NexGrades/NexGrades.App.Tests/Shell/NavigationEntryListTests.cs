using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NexGrades.App.Shell;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// The sidebar lists that replace the plain <see cref="ItemsControl"/>s of the WPF-UI template, read through their
/// automation peers. What another process sees is tested in <c>NexGrades.UiTests</c>.
/// </summary>
public sealed class NavigationEntryListTests
{
    private const string MenuId = "NavigationItems";
    private const string FooterId = "NavigationFooterItems";

    /// <summary>The types whose dependency properties the WPF-UI template can set on its list.</summary>
    private static readonly Type[] _settingOwners =
    [
        typeof(ItemsControl), typeof(Control), typeof(FrameworkElement), typeof(UIElement), typeof(Grid), typeof(DockPanel),
        typeof(Panel), typeof(KeyboardNavigation), typeof(ScrollViewer), typeof(VirtualizingPanel), typeof(AutomationProperties),
    ];

    [Fact]
    public void OnApplyTemplate_ReplacesBothLists_InPlace() => Run(sidebar =>
    {
        Assert.IsType<ScrollViewer>(sidebar.Menu.Parent, exactMatch: false);
        Assert.IsType<Grid>(sidebar.Footer.Parent);
        Assert.Equal([sidebar.First, sidebar.Second], sidebar.Menu.Items.Cast<object>());
        Assert.Equal([sidebar.Settings], sidebar.Footer.Items.Cast<object>());
        Assert.All([sidebar.First, sidebar.Second, sidebar.Settings], entry => Assert.True(entry is { ActualHeight: > 0, ActualWidth: > 0 }));
    });

    /// <summary>
    /// Compares with a fresh copy of the template, so a WPF-UI update that sets something new on its lists fails here
    /// instead of silently losing it.
    /// </summary>
    [Fact]
    public void OnApplyTemplate_KeepsEverySetting_OfTheTemplateLists() => Run(sidebar =>
    {
        var template = (FrameworkElement)sidebar.Navigation.Template.LoadContent();
        foreach (var list in new[] { sidebar.Menu, sidebar.Footer })
        {
            var id = AutomationProperties.GetAutomationId(list);
            var original = LogicalDescendants(template).OfType<ItemsControl>().Single(l => AutomationProperties.GetAutomationId(l) == id);
            var compared = 0;
            foreach (var setting in _settingOwners.SelectMany(DependencyPropertiesOf).Distinct())
            {
                // The name has no use outside the template; a read-only property is state, not a setting.
                if (setting == FrameworkElement.NameProperty
                    || setting.ReadOnly
                    || DependencyPropertyHelper.GetValueSource(original, setting).BaseValueSource is not (BaseValueSource.Local or BaseValueSource.ParentTemplate or BaseValueSource.ParentTemplateTrigger))
                {
                    continue;
                }

                compared++;
                if (setting == ItemsControl.ItemsPanelProperty)
                {
                    // Every loaded copy of the template has its own items panel template.
                    Assert.IsType<StackPanel>(list.ItemsPanel.LoadContent());
                    Assert.IsType<StackPanel>(original.ItemsPanel.LoadContent());
                }
                else
                {
                    Assert.True(Equals(original.GetValue(setting), list.GetValue(setting)), $"{id} lost {setting.OwnerType.Name}.{setting.Name}.");
                }
            }

            Assert.True(compared >= 5, $"Only {compared} settings of {id} were compared.");
        }
    });

    [Fact]
    public void Entries_AreListItemsWithPatterns() => Run(sidebar =>
    {
        var list = PeerOf(sidebar.Menu);
        Assert.Equal(AutomationControlType.List, list.GetAutomationControlType());
        var entries = list.GetChildren();
        Assert.Equal(["Synthetic first", "Synthetic second"], entries.Select(e => e.GetName()));
        Assert.Equal(["Nav.First", "Nav.Second"], entries.Select(e => e.GetAutomationId()));
        Assert.All(entries, entry =>
        {
            Assert.Equal(AutomationControlType.ListItem, entry.GetAutomationControlType());
            Assert.IsType<ISelectionItemProvider>(entry.GetPattern(PatternInterface.SelectionItem), exactMatch: false);
            Assert.IsType<IInvokeProvider>(entry.GetPattern(PatternInterface.Invoke), exactMatch: false);
            Assert.Null(entry.GetPattern(PatternInterface.ExpandCollapse));
        });
    });

    [Fact]
    public void Separator_HasNoPattern() => Run(sidebar =>
    {
        _ = sidebar.Navigation.MenuItems.Add(new NavigationViewItemSeparator());
        sidebar.LayOut();

        var separator = PeerOf(sidebar.Menu).GetChildren()[2];

        Assert.Null(separator.GetPattern(PatternInterface.SelectionItem));
        Assert.Null(separator.GetPattern(PatternInterface.Invoke));
    });

    [Fact]
    public void Select_OpensThePage_AndMovesTheSelection() => Run(sidebar =>
    {
        SelectionOf(sidebar.Menu, sidebar.Second).Select();

        Assert.Equal(typeof(SecondPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.Second);

        SelectionOf(sidebar.Footer, sidebar.Settings).Select();

        Assert.Equal(typeof(SettingsPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.Settings);
    });

    [Fact]
    public void Select_ChangesNothing_WhenTheNavigationIsCancelled() => Run(sidebar =>
    {
        var asked = 0;
        sidebar.Navigation.Navigating += (_, args) =>
        {
            // The focus has moved before the guard decides, as with a click, so pending input is committed.
            Assert.True(sidebar.Second.IsFocused);
            asked++;
            args.Cancel = true;
        };

        SelectionOf(sidebar.Menu, sidebar.Second).Select();

        Assert.Equal(1, asked);
        Assert.Equal(typeof(FirstPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.First);
    });

    [Fact]
    public void Select_Throws_WhenTheSidebarIsDisabled() => Run(sidebar =>
    {
        sidebar.Navigation.IsEnabled = false;

        _ = Assert.Throws<ElementNotEnabledException>(() => SelectionOf(sidebar.Menu, sidebar.Second).Select());
        Assert.Equal(typeof(FirstPage), sidebar.Shown);
    });

    [Fact]
    public void RemoveFromSelection_IsRefused_ForTheOpenPageOnly() => Run(sidebar =>
    {
        _ = Assert.Throws<InvalidOperationException>(() => SelectionOf(sidebar.Menu, sidebar.First).RemoveFromSelection());
        SelectionOf(sidebar.Menu, sidebar.Second).RemoveFromSelection();

        sidebar.AssertSelected(sidebar.First);
    });

    [Fact]
    public void Selection_FollowsBackNavigation() => Run(sidebar =>
    {
        Assert.True(sidebar.Navigation.Navigate(typeof(SecondPage)));

        Assert.True(sidebar.Navigation.GoBack());

        Assert.Equal(typeof(FirstPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.First);
    });

    [Fact]
    public void Selection_StaysOnTheOverview_WhileItsDetailPageIsOpen() => Run(sidebar =>
    {
        Assert.True(sidebar.Navigation.NavigateWithHierarchy(typeof(DetailPage)));

        Assert.Equal(typeof(DetailPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.First);
    });

    /// <summary>The Home page opens the School year page this way. WPF-UI then marks both entries as active.</summary>
    [Fact]
    public void Selection_IsTheOpenPage_WhenAnOverviewOpensAnother() => Run(sidebar =>
    {
        Assert.True(sidebar.Navigation.NavigateWithHierarchy(typeof(SecondPage)));

        Assert.Equal(typeof(SecondPage), sidebar.Shown);
        sidebar.AssertSelected(sidebar.Second);

        Assert.True(sidebar.Navigation.Navigate(typeof(FirstPage)));

        sidebar.AssertSelected(sidebar.First);
    });

    [Fact]
    public void ProbeWpfUiActiveState() => Run(sidebar =>
    {
        _ = sidebar.Navigation.NavigateWithHierarchy(typeof(SecondPage));
        var opened = $"{sidebar.First.IsActive}/{sidebar.Second.IsActive}/{ReferenceEquals(sidebar.Navigation.SelectedItem, sidebar.First)}";
        _ = sidebar.Navigation.Navigate(typeof(FirstPage));
        Assert.Equal("True/True/True then True/True", $"{opened} then {sidebar.First.IsActive}/{sidebar.Second.IsActive}");
    });

    private static AutomationPeer PeerOf(NavigationEntryList list) => UIElementAutomationPeer.CreatePeerForElement(list);

    private static ISelectionItemProvider SelectionOf(NavigationEntryList list, NavigationViewItem entry) =>
        (ISelectionItemProvider)PeerOf(list).GetChildren().Cast<ItemAutomationPeer>().Single(p => ReferenceEquals(p.Item, entry))
            .GetPattern(PatternInterface.SelectionItem);

    private static IEnumerable<DependencyProperty> DependencyPropertiesOf(Type owner) =>
        owner.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(DependencyProperty))
            .Select(field => (DependencyProperty)field.GetValue(null)!);

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalDescendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static void Run(Action<Sidebar> test) => SharedStaThread.Run(() =>
    {
        var sidebar = new Sidebar();
        try
        {
            test(sidebar);
        }
        finally
        {
            sidebar.Close();
        }
    });

    /// <summary>A shown sidebar with two entries, one footer entry and the first page open.</summary>
    private sealed class Sidebar
    {
        private readonly Window _window;

        public Sidebar()
        {
            // Mirrors App.xaml: the WPF-UI theme plus the shared shell styles (which include the control dictionary).
            _window = new Window { Width = 800, Height = 600 };
            _window.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
            _window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });

            Navigation = new GuardedNavigationView();
            Navigation.SetPageProviderService(new ActivatorPageProvider());
            First = CreateEntry("Nav.First", "Synthetic first", typeof(FirstPage));
            Second = CreateEntry("Nav.Second", "Synthetic second", typeof(SecondPage));
            Settings = CreateEntry("Nav.Last", "Synthetic settings", typeof(SettingsPage));
            _ = Navigation.MenuItems.Add(First);
            _ = Navigation.MenuItems.Add(Second);
            _ = Navigation.FooterMenuItems.Add(Settings);
            Navigation.Navigated += (_, args) => Shown = args.Page.GetType();
            _window.Content = Navigation;
            _window.Show();
            LayOut();

            var lists = VisualDescendants(Navigation).OfType<NavigationEntryList>().ToList();
            Menu = lists.Single(l => AutomationProperties.GetAutomationId(l) == MenuId);
            Footer = lists.Single(l => AutomationProperties.GetAutomationId(l) == FooterId);
            Assert.True(Navigation.Navigate(typeof(FirstPage)));
        }

        public GuardedNavigationView Navigation { get; }

        public NavigationEntryList Menu { get; }

        public NavigationEntryList Footer { get; }

        public NavigationViewItem First { get; }

        public NavigationViewItem Second { get; }

        public NavigationViewItem Settings { get; }

        public Type? Shown { get; private set; }

        public void LayOut() => _window.UpdateLayout();

        public void Close() => _window.Close();

        public void AssertSelected(NavigationViewItem expected)
        {
            Assert.All([(Menu, First), (Menu, Second), (Footer, Settings)], pair =>
                Assert.Equal(ReferenceEquals(pair.Item2, expected), SelectionOf(pair.Item1, pair.Item2).IsSelected));
            Assert.All([Menu, Footer], list =>
                Assert.Equal(list.Items.Contains(expected) ? 1 : 0, ((ISelectionProvider)PeerOf(list).GetPattern(PatternInterface.Selection)).GetSelection().Length));
        }

        private static NavigationViewItem CreateEntry(string id, string name, Type page)
        {
            var entry = new NavigationViewItem(name, page);
            AutomationProperties.SetAutomationId(entry, id);
            AutomationProperties.SetName(entry, name);
            return entry;
        }

        private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var descendant in VisualDescendants(child))
                {
                    yield return descendant;
                }
            }
        }
    }

    private sealed class ActivatorPageProvider : Wpf.Ui.Abstractions.INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => Activator.CreateInstance(pageType);
    }

    public sealed class FirstPage : Page
    {
    }

    public sealed class SecondPage : Page
    {
    }

    public sealed class SettingsPage : Page
    {
    }

    public sealed class DetailPage : Page
    {
    }
}
