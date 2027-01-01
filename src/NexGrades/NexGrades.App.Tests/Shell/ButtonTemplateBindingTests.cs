using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// Guards the workaround for WPF-UI 4.3.0 (lepoco/wpfui#1694): the stock button template sets the button's own
/// Foreground from a <c>TemplatedParent</c> binding, which logs binding error 40 for every press of a button inside a
/// <see cref="ContentDialog"/> or other template. The test inspects the template the app resolves, because a pressed
/// state cannot be reproduced without a visible window and real input.
/// It also guards the style around that template: it must build on the WPF-UI style, or every button loses its
/// theme colours, its padding and the Secondary appearance, and a Transparent button shows black text in the dark
/// theme (issue #417).
/// </summary>
public sealed class ButtonTemplateBindingTests
{
    private static readonly Uri ShellStyles = new("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml");

    [Theory]
    [InlineData(typeof(Wpf.Ui.Controls.Button))]
    [InlineData(typeof(Anchor))]
    public void ControlTemplate_HasNoTemplatedParentBindingOnTheButtonItself_ForUiButtons(Type buttonType)
    {
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();

            var style = Assert.IsType<Style>(Application.Current.Resources[buttonType]);
            var template = Assert.IsType<ControlTemplate>(Assert.Single(style.Setters.OfType<Setter>(), s => s.Property == Control.TemplateProperty).Value);

            var offending = template.Triggers
                .SelectMany(GetSetters)
                .Where(setter => setter.TargetName is null
                    && setter.Value is Binding { RelativeSource.Mode: RelativeSourceMode.TemplatedParent })
                .Select(setter => setter.Property.Name)
                .ToList();

            Assert.Empty(offending);
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Dark, ControlAppearance.Transparent, true, "ButtonForeground")]
    [InlineData(ApplicationTheme.Light, ControlAppearance.Transparent, true, "ButtonForeground")]
    [InlineData(ApplicationTheme.Dark, ControlAppearance.Transparent, false, "ButtonForegroundDisabled")]
    [InlineData(ApplicationTheme.Light, ControlAppearance.Transparent, false, "ButtonForegroundDisabled")]
    [InlineData(ApplicationTheme.Dark, ControlAppearance.Secondary, true, "ButtonForeground")]
    [InlineData(ApplicationTheme.Light, ControlAppearance.Secondary, true, "ButtonForeground")]
    public void Foreground_IsTheThemeBrush_ForTextAndIcon(
        ApplicationTheme theme, ControlAppearance appearance, bool isEnabled, string brushKey)
    {
        SharedStaThread.Run(() =>
        {
            var button = new Wpf.Ui.Controls.Button
            {
                Content = "Text",
                Icon = new SymbolIcon(SymbolRegular.Edit24),
                Appearance = appearance,
                IsEnabled = isEnabled,
            };
            var host = Realize(theme, button);

            var expected = ColorOf(host.FindResource(brushKey));
            Assert.Equal(expected, ColorOf(button.Foreground));
            Assert.Equal(expected, ColorOf(Assert.Single(Descendants(button).OfType<System.Windows.Controls.TextBlock>(), x => x.Text == "Text").Foreground));
            Assert.Equal(expected, ColorOf(Assert.Single(Descendants(button).OfType<SymbolIcon>()).Foreground));
        });
    }

    [Theory]
    [InlineData(ApplicationTheme.Dark)]
    [InlineData(ApplicationTheme.Light)]
    public void Brushes_ForPointerOverAndPressed_AreTheThemeBrushes_ForATransparentButton(ApplicationTheme theme)
    {
        SharedStaThread.Run(() =>
        {
            var button = new Wpf.Ui.Controls.Button { Content = "Text", Appearance = ControlAppearance.Transparent };
            var host = Realize(theme, button);

            // Pointer over keeps the foreground and changes the background; pressed takes PressedForeground.
            Assert.Equal(ColorOf(host.FindResource("ButtonBackgroundPointerOver")), ColorOf(button.MouseOverBackground));
            Assert.Equal(ColorOf(host.FindResource("ButtonBackgroundPressed")), ColorOf(button.PressedBackground));
            Assert.Equal(ColorOf(host.FindResource("ButtonForegroundPressed")), ColorOf(button.PressedForeground));
            Assert.Equal(Colors.Transparent, ColorOf(button.Background));
        });
    }

    [Theory]
    [InlineData(typeof(Wpf.Ui.Controls.Button))]
    [InlineData(typeof(Anchor))]
    public void Appearance_IsSecondaryUnlessAViewSaysOtherwise(Type buttonType)
    {
        SharedStaThread.Run(() =>
        {
            var button = (Wpf.Ui.Controls.Button)Activator.CreateInstance(buttonType)!;

            Realize(ApplicationTheme.Dark, button);

            Assert.Equal(ControlAppearance.Secondary, button.Appearance);
        });
    }

    /// <summary>Lays out <paramref name="button"/> under the dictionaries App.xaml merges, in the given theme.</summary>
    private static StackPanel Realize(ApplicationTheme theme, UIElement button)
    {
        EnsureApplicationResources();
        var host = new StackPanel();
        host.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = ShellStyles });
        host.Children.Add(button);
        host.Measure(new Size(500, 500));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        return host;
    }

    private static Color ColorOf(object brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>Gives the test an <see cref="Application"/> with the theme and shell dictionaries App.xaml merges.</summary>
    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = ShellStyles });
    }

    private static IEnumerable<Setter> GetSetters(TriggerBase trigger) => trigger switch
    {
        Trigger single => single.Setters.OfType<Setter>(),
        MultiTrigger multi => multi.Setters.OfType<Setter>(),
        _ => [],
    };
}
