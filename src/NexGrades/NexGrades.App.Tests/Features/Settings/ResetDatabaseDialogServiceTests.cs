using System.Diagnostics.CodeAnalysis;
using System.Windows;
using NexGrades.App.Features.Settings;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Features.Settings;

[Collection(SharedTelemetryState.Name)]
public sealed class ResetDatabaseDialogServiceTests
{
    // The fake dialog service answers at once, so ConfirmAsync completes synchronously on the shared STA thread.
    [SuppressMessage("Usage", "VSTHRD002:Avoid problematic synchronous waits", Justification = "The task is already completed; the test must stay on the shared STA thread that owns the WPF application.")]
    private static (bool Confirmed, int Shown) Run(ContentDialogResult press, bool tick)
    {
        var result = (Confirmed: false, Shown: 0);
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();
            var (service, fake) = FakeContentDialogService.Create(press);
            fake.Responder = dialog =>
            {
                ((ResetDatabaseDialogViewModel)dialog.DataContext).IsConfirmed = tick;
                return press;
            };

            var task = new ResetDatabaseDialogService(service).ConfirmAsync();
            Assert.True(task.IsCompletedSuccessfully);
            result = (task.Result, fake.Shown);
        });
        return result;
    }

    [Fact]
    public void ConfirmAsync_ReturnsTrue_WhenPrimaryIsPressedAndTheAcknowledgementIsTicked()
    {
        var (confirmed, shown) = Run(ContentDialogResult.Primary, tick: true);

        Assert.True(confirmed);
        Assert.Equal(1, shown);
    }

    [Fact]
    public void ConfirmAsync_ReturnsFalse_WhenPrimaryIsPressedWithoutTheAcknowledgement()
    {
        Assert.False(Run(ContentDialogResult.Primary, tick: false).Confirmed);
    }

    [Theory]
    [InlineData(ContentDialogResult.None)]
    [InlineData(ContentDialogResult.Secondary)]
    public void ConfirmAsync_ReturnsFalse_WhenPrimaryIsNotPressed(ContentDialogResult press)
    {
        Assert.False(Run(press, tick: true).Confirmed);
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
}
