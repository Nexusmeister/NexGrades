using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Appearance;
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

            Run("controlsOnly", [new ThemesDictionary { Theme = ApplicationTheme.Dark }, new ControlsDictionary()], report);
            Run("shell", [new ThemesDictionary { Theme = ApplicationTheme.Dark }, new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") }], report);
        });
        Assert.Fail(report.ToString());
    }

    private static void Run(string name, ResourceDictionary[] dictionaries, StringBuilder report)
    {
        var window = new Window { Left = -2000, Top = -2000, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        foreach (var dictionary in dictionaries)
        {
            window.Resources.MergedDictionaries.Add(dictionary);
        }

        var button = new Wpf.Ui.Controls.Button { Content = "Text" };
        window.Content = button;
        window.Show();
        window.UpdateLayout();
        report.Append(CultureInfo.InvariantCulture, $"[{name} fg={button.Foreground} {Source(button, Control.ForegroundProperty)} bg={button.Background} {Source(button, Control.BackgroundProperty)} tmpl={Source(button, Control.TemplateProperty)} pad={Source(button, Control.PaddingProperty)} font={Source(button, Control.FontSizeProperty)}");
        for (var style = window.FindResource(typeof(Wpf.Ui.Controls.Button)) as Style; style is not null; style = style.BasedOn)
        {
            report.Append(" STYLE:");
            foreach (var setter in style.Setters.OfType<Setter>())
            {
                var value = setter.Value is DynamicResourceExtension dynamic ? $"Dyn({dynamic.ResourceKey})" : setter.Value?.GetType().Name;
                report.Append(CultureInfo.InvariantCulture, $" {setter.Property.OwnerType.Name}.{setter.Property.Name}={value}");
            }
        }

        report.Append("] ");
        window.Close();
    }

    private static string Source(DependencyObject target, DependencyProperty property)
    {
        var source = DependencyPropertyHelper.GetValueSource(target, property);
        return $"({source.BaseValueSource}{(source.IsExpression ? " expr" : string.Empty)})";
    }
}
