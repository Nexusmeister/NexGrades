using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.Domain.Maintenance;
using Wpf.Ui;
using Wpf.Ui.Extensions;

namespace NexGrades.App.Shell;

/// <summary>
/// Tells the user, once per start, that a scheduled database reset was not applied and that the data is unchanged.
/// Without it the user would wait for an empty grade book and find the old data, with no explanation. It shows
/// nothing on a normal start or after a successful reset. Showing the notice is optional, so nothing here may stop
/// the app: a failure is logged by exception type only.
/// </summary>
/// <param name="resetOutcome">Holds what the startup did with the reset.</param>
/// <param name="dialogService">Shows the dialog in the main window; the shell must have set its host.</param>
/// <param name="logger">Logs a failure with a constant message and the exception type only.</param>
public sealed partial class AbandonedResetNotice(
    StartupResetOutcome resetOutcome,
    IContentDialogService dialogService,
    ILogger<AbandonedResetNotice> logger)
{
    /// <summary>
    /// The resource text of the notice for a reason. Each reason has its own whole message, which also points to the
    /// Settings page to try again, so no sentence is joined from fragments.
    /// </summary>
    /// <param name="reason">Why the reset was abandoned.</param>
    /// <returns>The message in the current UI language.</returns>
    /// <remarks>
    /// Throws <c>UnreachableException</c> for a reason without an arm, so a new reason needs its own message instead of
    /// silently showing another reason's text.
    /// </remarks>
    public static string MessageFor(DatabaseResetAbandonReason reason) => reason switch
    {
        DatabaseResetAbandonReason.FileInUse => TextResources.Text("Shell_ResetAbandoned_FileInUse_Message"),
        DatabaseResetAbandonReason.BackupMissing => TextResources.Text("Shell_ResetAbandoned_BackupMissing_Message"),
        DatabaseResetAbandonReason.DatabaseExists => TextResources.Text("Shell_ResetAbandoned_DatabaseExists_Message"),
        _ => throw new UnreachableException(),
    };

    /// <summary>
    /// Shows the notice with only an OK button when the start abandoned a reset, and waits until it is closed. A
    /// second call in the same start shows nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the dialog.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The notice is optional; whatever fails must not stop the app.")]
    public async Task ShowIfAbandonedAsync(CancellationToken cancellationToken = default)
    {
        if (!resetOutcome.TryTakeAbandonedNotice(out var reason))
        {
            return;
        }

        try
        {
            _ = await dialogService.ShowSimpleDialogAsync(
                new SimpleContentDialogCreateOptions
                {
                    Title = TextResources.Text("Shell_ResetAbandoned_Title"),
                    Content = MessageFor(reason),
                    CloseButtonText = TextResources.Text("Common_Ok"),
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogShowFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Showing the abandoned database reset notice failed: {ExceptionType}")]
    private partial void LogShowFailed(string exceptionType);
}
