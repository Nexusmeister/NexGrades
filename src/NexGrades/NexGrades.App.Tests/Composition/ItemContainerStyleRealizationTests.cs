using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Extensions;
using NexGrades.App.Features.Students;
using NexGrades.App.Logging;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Composition;

/// <summary>
/// Realizes list and combo box item containers. A style whose <c>TargetType</c> does not match the container type
/// (for example <c>ListViewItem</c> over Wpf.Ui's <c>ui:ListViewItem</c>) loads fine and throws only when an item
/// is realized, which <see cref="XamlLoadTests"/> never reaches because it loads pages with no items.
/// </summary>
[Collection(SharedTelemetryState.Name)]
public class ItemContainerStyleRealizationTests
{
    [Fact]
    public void StudentPage_AppliesNoteItemStyle_WhenNoteIsRealized()
    {
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();

            var dbPath = Path.Combine(Path.GetTempPath(), $"nexgrades-realize-test-{Guid.NewGuid():N}.db");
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

            var page = host.Services.GetRequiredService<StudentPage>();
            var note = new NoteRow(1, "Synthetic note text", null, "01.01.2026 10:00", null, false, null);
            page.ViewModel.IsExistingStudent = true;
            page.ViewModel.Notes = [note];

            Layout(page);
            var tabs = Assert.IsType<TabControl>(page.FindName("DetailTabs"));
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(IsNotesTab);

            Layout(page);

            var list = Descendants<ListView>(page).Single(l => AutomationProperties.GetAutomationId(l) == "Student.Notes.List");
            var container = Assert.IsAssignableFrom<ListViewItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Equal(note.AutomationName, AutomationProperties.GetName(container));
        });
    }

    [Theory]
    [InlineData("Ng.ComboBoxItem.Label")]
    [InlineData("Ng.ComboBoxItem.Name")]
    [InlineData("Ng.ComboBoxItem.DisplayText")]
    [InlineData("Ng.ComboBoxItem.Path")]
    public void ComboBoxItem_AppliesItemContainerStyle_WhenLaidOut(string styleKey)
    {
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();

            var styles = new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/DesignSystem/Styles.xaml") };
            var option = new Option("Synthetic one");
            var container = new ComboBoxItem
            {
                Style = (Style)styles[styleKey]!,
                Content = option,
                DataContext = option,
            };

            Layout(container);

            Assert.Equal("Synthetic one", AutomationProperties.GetName(container));
        });
    }

    private static bool IsNotesTab(TabItem item) => AutomationProperties.GetAutomationId(item) == "Student.Tab.Notes";

    private static void Layout(FrameworkElement element)
    {
        element.Measure(new Size(800, 600));
        element.Arrange(new Rect(0, 0, 800, 600));
        element.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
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

    private sealed record Option(string Text)
    {
        public string Label => Text;

        public string Name => Text;

        public string DisplayText => Text;

        public string Path => Text;
    }
}
