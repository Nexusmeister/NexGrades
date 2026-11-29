namespace NexGrades.App.Infrastructure;

/// <summary>
/// Ends the app and starts it again, for changes that apply only after a restart (the language). An abstraction so
/// view models can be tested.
/// </summary>
public interface IAppRestarter
{
    /// <summary>
    /// Remembers that the app is to start again and begins a normal shutdown. A pending update is installed by the
    /// updater, which also starts the app. Call it on the UI thread, after the current page agreed to be left.
    /// </summary>
    void RequestRestart();

    /// <summary>
    /// Starts the new process if a restart was requested and no update was handed to the updater. Called at the very end
    /// of the exit handler, when the database, log and settings files are released. Never throws.
    /// </summary>
    /// <param name="updateApplied">Whether the updater was started, which restarts the app itself.</param>
    void LaunchRequestedProcess(bool updateApplied);
}
