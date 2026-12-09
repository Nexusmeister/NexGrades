using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
/// </summary>
public sealed class ButtonTemplateBindingTests
{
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

    /// <summary>Gives the test an <see cref="Application"/> with the theme and shell dictionaries App.xaml merges.</summary>
    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
    }

    private static IEnumerable<Setter> GetSetters(TriggerBase trigger) => trigger switch
    {
        Trigger single => single.Setters.OfType<Setter>(),
        MultiTrigger multi => multi.Setters.OfType<Setter>(),
        _ => [],
    };
}
