using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Grades;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Localization;

/// <summary>
/// Pins the culture setup behind bug #313: the UI thread's own culture is lost when the <c>async void</c> startup
/// chain returns to the dispatcher, so every reader of UI text and formats must use the cultures
/// <see cref="UiCultureApplier.Apply"/> applied, not the thread's. The test process is pinned to en-US, so the applied
/// cultures here are English and the "wrong" ambient thread culture is German, the way a German Windows with the
/// English language setting looks.
/// </summary>
[Collection(AppliedCultureState.Name)]
public sealed class AppliedCultureTests
{
    private static readonly CultureInfo _german = CultureInfo.GetCultureInfo("de-DE");
    private static readonly UiCultures _english = new(CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("en-GB"));

    [Fact]
    public void Text_ReturnsAppliedEnglish_WhenThreadUiCultureIsGerman()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(_english);

            Assert.Equal("Save", TextResources.Text("Common_Save"));
        });
    }

    [Fact]
    public void Format_UsesAppliedTextAndFormatCultures_WhenThreadCulturesAreGerman()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(new UiCultures(CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("en-US")));

            Assert.Equal("Weight 12.5%", TextResources.Format("Students_Grades_Weight_Format", 12.5m));
        });
    }

    [Fact]
    public void Format_UsesGermanNumbersInEnglishText_WhenAppliedFormatIsGermanAndUiIsEnglish()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(new UiCultures(CultureInfo.GetCultureInfo("en"), _german));

            Assert.Equal("Weight 12,5%", TextResources.Format("Students_Grades_Weight_Format", 12.5m));
        });
    }


    [Fact]
    public void Format_FillsPlaceholdersInAppliedFormatCulture_WhenThreadCultureIsDifferent()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(new UiCultures(CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("en-US")));

            Assert.Equal("2.50", GradeAverageFormatter.Format(2.5m));
        });
    }

    [Fact]
    public void FormatCulture_IsGermanAverageText_WhenAppliedFormatIsGermanAndThreadIsEnglish()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            TextResources.SetApplied(new UiCultures(CultureInfo.GetCultureInfo("de"), _german));

            Assert.Equal("2,50", GradeAverageFormatter.Format(2.5m));
            Assert.Equal("Speichern", TextResources.Text("Common_Save"));
        }
        finally
        {
            TextResources.SetApplied(null);
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ProvideValue_ReturnsAppliedEnglish_WhenThreadUiCultureIsGerman()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(_english);

            Assert.Equal("Save", new TextExtension("Common_Save").ProvideValue(null!));
        });
    }

    [Fact]
    public async Task Text_ReturnsAppliedEnglish_OnThreadPoolThread()
    {
        await InAmbientGermanAsync(async () =>
        {
            TextResources.SetApplied(_english);

            var text = await Task.Run(() =>
            {
                // A pool thread starts from the default thread cultures; make them German to prove the applied ones win.
                CultureInfo.CurrentUICulture = _german;
                return TextResources.Text("Common_Save");
            });

            Assert.Equal("Save", text);
        });
    }

    [Fact]
    public void Text_ReturnsAppliedEnglish_OnNewThreadWithGermanCulture()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(_english);
            string? text = null;
            var thread = new Thread(() =>
            {
                Thread.CurrentThread.CurrentUICulture = _german;
                text = TextResources.Text("Common_Save");
            });
            thread.Start();
            thread.Join();

            Assert.Equal("Save", text);
        });
    }

    [Fact]
    public void Apply_ExposesCulturesThroughTextResources_WhenCalled()
    {
        InAmbientGerman(() =>
        {
            UiCultureApplier.Apply(_english);

            // The thread cultures that Apply set are what the async startup chain loses; the process-wide value stays.
            CultureInfo.CurrentUICulture = _german;
            CultureInfo.CurrentCulture = _german;

            Assert.Same(_english.Ui, TextResources.UiCulture);
            Assert.Same(_english.Format, TextResources.FormatCulture);
        });
    }

    [Fact]
    public void Cultures_FallBackToThreadCultures_WhenNothingIsApplied()
    {
        InAmbientGerman(() =>
        {
            Assert.Same(CultureInfo.CurrentUICulture, TextResources.UiCulture);
            Assert.Same(CultureInfo.CurrentCulture, TextResources.FormatCulture);
            Assert.Equal("Speichern", TextResources.Text("Common_Save"));
        });
    }

    [Fact]
    public void Cultures_FallBackToThreadCultures_AfterAppliedIsCleared()
    {
        InAmbientGerman(() =>
        {
            TextResources.SetApplied(_english);
            TextResources.SetApplied(null);

            Assert.Equal("Speichern", TextResources.Text("Common_Save"));
        });
    }

    /// <summary>
    /// Reproduces the real mechanism on the UI thread: the startup is an <c>async void</c> method that applies the
    /// cultures after an await, and a later, separate dispatcher callback reads the text while the Windows (thread)
    /// culture is German.
    /// </summary>
    [Fact]
    [SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Mirrors App.OnStartup, the async void chain whose lost thread culture is the bug under test.")]
    [SuppressMessage("Usage", "VSTHRD001:Avoid legacy thread switching APIs", Justification = "The test drives the WPF dispatcher directly.")]
    [SuppressMessage("Usage", "MA0147:Avoid async void method for delegate", Justification = "Mirrors App.OnStartup.")]
    [SuppressMessage("Maintainability", "MA0051:Method is too long", Justification = "One scenario read top to bottom: set-up, async void startup, dispatcher frame and restore.")]
    public void Text_ResolvesEnglish_InLaterDispatcherCallback_AfterAsyncVoidStartupApplied()
    {
        string? textLater = null;
        CultureInfo? threadUiLater = null;
        CultureInfo? threadFormatLater = null;
        Exception? failure = null;
        var appDispatcherIsThis = false;

        SharedStaThread.Run(() =>
        {
            EnsureApplication();
            var dispatcher = Dispatcher.CurrentDispatcher;
            appDispatcherIsThis = Application.Current?.Dispatcher == dispatcher;
            var thread = Thread.CurrentThread;
            var previousUi = thread.CurrentUICulture;
            var previousFormat = thread.CurrentCulture;
            thread.CurrentUICulture = _german;
            thread.CurrentCulture = _german;
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Normal, (_, _) => frame.Continue = false, dispatcher);
            try
            {
                async void Startup()
                {
                    try
                    {
                        await Task.Delay(10);
                        UiCultureApplier.Apply(_english);

                        // A separate callback, queued after the chain's Apply, like the next command or page navigation.
                        _ = dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                        {
                            textLater = TextResources.Text("Common_Save");
                            threadUiLater = CultureInfo.CurrentUICulture;
                            threadFormatLater = CultureInfo.CurrentCulture;
                            frame.Continue = false;
                        });
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        frame.Continue = false;
                    }
                }

                _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, Startup);
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                timeout.Stop();
                TextResources.SetApplied(null);
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
                CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                thread.CurrentUICulture = previousUi;
                thread.CurrentCulture = previousFormat;
            }
        });

        Assert.Null(failure);
        Assert.Equal("Save", textLater);
        // Apply queues the thread-culture assignment only when a WPF Application runs on this dispatcher. WPF allows one
        // Application per process and other tests may have ended it, so this part is checked only when it is alive.
        if (appDispatcherIsThis)
        {
            Assert.Equal("en", threadUiLater?.Name);
            Assert.Equal("en-GB", threadFormatLater?.Name);
        }
    }

    [Fact]
    public void LocText_LoadsAppliedEnglish_WhenThreadCultureIsGerman()
    {
        object? title = null;
        object? unlock = null;

        SharedStaThread.Run(() =>
        {
            EnsureApplication();
            var thread = Thread.CurrentThread;
            var previousUi = thread.CurrentUICulture;
            thread.CurrentUICulture = _german;
            try
            {
                TextResources.SetApplied(_english);

                // A page created after startup: its XAML reads {loc:Text ...} when it loads.
                var bar = new YearLockBar();
                var infoBars = FindDescendants<InfoBar>(bar).ToList();
                title = infoBars[0].Title;
                unlock = ((Wpf.Ui.Controls.Button)infoBars[0].Content).Content;
            }
            finally
            {
                TextResources.SetApplied(null);
                thread.CurrentUICulture = previousUi;
            }
        });

        Assert.Equal("Closed school year", title);
        Assert.Equal("Unlock year…", unlock);
    }

    [Fact]
    public void LocText_LoadsGerman_WhenNothingIsAppliedAndThreadCultureIsGerman()
    {
        object? title = null;

        SharedStaThread.Run(() =>
        {
            EnsureApplication();
            var thread = Thread.CurrentThread;
            var previousUi = thread.CurrentUICulture;
            thread.CurrentUICulture = _german;
            try
            {
                title = FindDescendants<InfoBar>(new YearLockBar()).First().Title;
            }
            finally
            {
                thread.CurrentUICulture = previousUi;
            }
        });

        Assert.Equal("Abgeschlossenes Schuljahr", title);
    }

    [Fact]
    public void Parse_ResolvesAppliedEnglish_ForLocTextInXaml()
    {
        object? content = null;

        SharedStaThread.Run(() =>
        {
            var thread = Thread.CurrentThread;
            var previousUi = thread.CurrentUICulture;
            thread.CurrentUICulture = _german;
            try
            {
                TextResources.SetApplied(_english);
                const string Xaml = "<TextBlock xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                    + "xmlns:loc=\"clr-namespace:NexGrades.App.Localization;assembly=NexGrades.App\" Text=\"{loc:Text Common_Save}\"/>";
                content = ((System.Windows.Controls.TextBlock)XamlReader.Parse(Xaml)).Text;
            }
            finally
            {
                TextResources.SetApplied(null);
                thread.CurrentUICulture = previousUi;
            }
        });

        Assert.Equal("Save", content);
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>Gives the views an <see cref="Application"/> with the theme and control dictionaries, as App.xaml does.</summary>
    private static void EnsureApplication()
    {
        if (Application.Current is not null)
        {
            return;
        }

        Application application;
        try
        {
            application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }
        catch (InvalidOperationException)
        {
            // WPF allows one Application per process and an earlier test has already ended it; views still load without one.
            return;
        }

        application.Resources.MergedDictionaries.Add(new ThemesDictionary());
        application.Resources.MergedDictionaries.Add(new ControlsDictionary());
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
    }

    /// <summary>Runs the body with German thread cultures and restores every piece of global culture state afterwards.</summary>
    private static void InAmbientGerman(Action body)
    {
        var restore = SetAmbientGerman();
        try
        {
            body();
        }
        finally
        {
            restore();
        }
    }

    private static async Task InAmbientGermanAsync(Func<Task> body)
    {
        var restore = SetAmbientGerman();
        try
        {
            await body();
        }
        finally
        {
            restore();
        }
    }

    private static Action SetAmbientGerman()
    {
        var ui = CultureInfo.CurrentUICulture;
        var format = CultureInfo.CurrentCulture;
        var defaultUi = CultureInfo.DefaultThreadCurrentUICulture;
        var defaultFormat = CultureInfo.DefaultThreadCurrentCulture;
        CultureInfo.CurrentUICulture = _german;
        CultureInfo.CurrentCulture = _german;
        return () =>
        {
            TextResources.SetApplied(null);
            CultureInfo.DefaultThreadCurrentUICulture = defaultUi;
            CultureInfo.DefaultThreadCurrentCulture = defaultFormat;
            CultureInfo.CurrentUICulture = ui;
            CultureInfo.CurrentCulture = format;
        };
    }
}
