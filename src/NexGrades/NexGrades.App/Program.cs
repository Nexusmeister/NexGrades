using Velopack;

namespace NexGrades.App;

/// <summary>
/// The entry point. It replaces the <c>Main</c> that WPF generates from <c>App.xaml</c>, because Velopack must run
/// before anything else: during install, update and uninstall the installer starts the app with hook arguments, and
/// <see cref="VelopackApp.Run"/> handles those and exits at once. On a normal start it returns and the app runs.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args) =>
        Start(
            args,
            static a => VelopackApp.Build().SetArgs(a).Run(),
            static () =>
            {
                var app = new App();
                app.InitializeComponent();
                return app.Run();
            });

    /// <summary>
    /// Handles the installer hooks first and only then runs the application. The order matters: a hook run must end
    /// the process before any WPF object is created. Both steps are parameters so the order can be tested.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="handleInstallerHooks">Handles the installer's hook arguments; returns on a normal start.</param>
    /// <param name="runApplication">Creates and runs the application and returns its exit code.</param>
    /// <returns>The exit code of the application.</returns>
    internal static int Start(string[] args, Action<string[]> handleInstallerHooks, Func<int> runApplication)
    {
        handleInstallerHooks(args);
        return runApplication();
    }
}
