using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

public sealed class ProbeTests
{
    [Fact]
    public void Probe()
    {
        var report = new StringBuilder();
        SharedStaThread.Run(() =>
        {
            if (Application.Current is null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            foreach (var theme in new[] { ApplicationTheme.Dark, ApplicationTheme.Light })
            {
                var host = new StackPanel();
                host.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
                host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
                foreach (var appearance in new[] { ControlAppearance.Secondary, ControlAppearance.Transparent })
                {
                    var button = new Wpf.Ui.Controls.Button { Content = "Text", Icon = new SymbolIcon(SymbolRegular.Edit24), Appearance = appearance };
                    host.Children.Add(button);
                    host.Measure(new Size(500, 500));
                    host.Arrange(new Rect(0, 0, 500, 500));
                    host.UpdateLayout();
                    report.Append(CultureInfo.InvariantCulture, $"[{theme} {appearance} fg={button.Foreground} src={DependencyPropertyHelper.GetValueSource(button, Control.ForegroundProperty).BaseValueSource} key={host.FindResource("ButtonForeground")}");
                    Walk(button, report);
                    report.Append("] ");
                }
            }

            var merged = Application.Current!.Resources.MergedDictionaries;
            merged.Clear();
            merged.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
            merged.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
            foreach (var theme in new[] { ApplicationTheme.Dark, ApplicationTheme.Light, ApplicationTheme.Dark })
            {
                ApplicationThemeManager.Apply(theme);
                var host = new StackPanel();
                foreach (var appearance in new[] { ControlAppearance.Secondary, ControlAppearance.Transparent })
                {
                    var button = new Wpf.Ui.Controls.Button { Content = "Text", Appearance = appearance };
                    host.Children.Add(button);
                    host.Measure(new Size(500, 500));
                    host.Arrange(new Rect(0, 0, 500, 500));
                    host.UpdateLayout();
                    report.Append(CultureInfo.InvariantCulture, $"[app {theme} {appearance} fg={button.Foreground} src={DependencyPropertyHelper.GetValueSource(button, Control.ForegroundProperty).BaseValueSource} key={Application.Current.FindResource("ButtonForeground")}");
                    Walk(button, report);
                    report.Append("] ");
                }
            }
        });
        Assert.Fail(report.ToString());
    }

    private static void Walk(DependencyObject root, StringBuilder report)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.TextBlock text)
            {
                report.Append(CultureInfo.InvariantCulture, $" {child.GetType().Name}:{text.Foreground}/{DependencyPropertyHelper.GetValueSource(text, System.Windows.Controls.TextBlock.ForegroundProperty).BaseValueSource}");
            }
            else if (child is IconElement icon)
            {
                report.Append(CultureInfo.InvariantCulture, $" {child.GetType().Name}:{icon.Foreground}");
            }

            Walk(child, report);
        }
    }
}
