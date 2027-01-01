using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>
/// One run of the real app, with its own throwaway database and settings file. Everything is found through the
/// window of the process started here, and only that process is ever stopped.
/// </summary>
internal sealed partial class AppSession : IDisposable
{
    private const int WindowWidth = 1000;
    private const int WindowHeight = 700;

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"nexgrades-ui-{Guid.NewGuid():N}");
    private readonly DateTimeOffset _started = DateTimeOffset.Now;
    private readonly string _testName;
    private readonly List<string> _expectedWarnings = [];
    private int _starts;
    private Process? _process;
    private AutomationElement? _window;

    private AppSession(string testName, AppVariant variant)
    {
        _testName = testName;
        Variant = variant;
        _ = Directory.CreateDirectory(_directory);
    }

    public AppVariant Variant { get; }

    public string DatabasePath => Path.Combine(_directory, "ui.db");

    private string SettingsPath => Path.Combine(_directory, "settings.json");

    private static string ArtifactDirectory
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("NEXGRADES_UI_ARTIFACTS");
            var directory = string.IsNullOrWhiteSpace(configured) ? Path.Combine(AppContext.BaseDirectory, "ui-artifacts") : configured;
            _ = Directory.CreateDirectory(directory);
            return directory;
        }
    }

    /// <summary>
    /// Starts the app, runs <paramref name="test"/> against its main window and checks that the app logged no error.
    /// On a failure it keeps a screenshot, the UI Automation tree and the log as artifacts. The app is stopped and its
    /// files are removed however the test ends.
    /// </summary>
    /// <param name="testName">Names the artifacts of this run.</param>
    /// <param name="variant">Theme and language.</param>
    /// <param name="onboarding">
    /// Whether the app may open the first-start onboarding. Otherwise the settings file says it was dismissed.
    /// </param>
    /// <param name="test">The steps of the test.</param>
    public static void Run(string testName, AppVariant variant, bool onboarding, Action<AppSession> test)
    {
        using var session = new AppSession(testName, variant);
        session.StartAndRun(onboarding, test);
    }

    /// <summary>As <see cref="Run"/>, but on a database filled before the app starts, without the onboarding.</summary>
    /// <param name="testName">Names the artifacts of this run.</param>
    /// <param name="variant">Theme and language.</param>
    /// <param name="seed">Creates and fills the database at the given path.</param>
    /// <param name="test">The steps of the test.</param>
    public static async Task RunSeededAsync(string testName, AppVariant variant, Func<string, Task> seed, Action<AppSession> test)
    {
        using var session = new AppSession(testName, variant);
        await seed(session.DatabasePath);
        session.StartAndRun(onboarding: false, test);
    }

    private void StartAndRun(bool onboarding, Action<AppSession> test)
    {
        try
        {
            Start(onboarding);
            test(this);
            Assert.True(_process is { HasExited: false }, "The app ended during the test.");
            AssertCleanLog();
        }
        catch
        {
            SaveFailureArtifacts();
            throw;
        }
    }

    /// <summary>
    /// The log must show every start and no error, nor a warning of the app itself: a page that fails to load often
    /// only logs a warning and looks empty. Warnings of libraries are allowed.
    /// </summary>
    private void AssertCleanLog()
    {
        var log = ReadLog();
        var starts = log.Count(line => line.Contains("starting on", StringComparison.Ordinal));
        Assert.True(starts == _starts, $"The log has {starts} \"starting on\" lines instead of {_starts}, so it does not show this run.");
        foreach (var warning in _expectedWarnings)
        {
            var expected = _expectedWarnings.Count(w => string.Equals(w, warning, StringComparison.Ordinal));
            var logged = log.Count(line => IsWarning(line, warning));
            Assert.True(logged == expected, $"The app logged the warning '{warning}' {logged} times instead of {expected}.");
        }

        var problems = log.Where(line => line.Contains("[ERR]", StringComparison.Ordinal)
            || line.Contains("[FTL]", StringComparison.Ordinal)
            || (line.Contains("[WRN] NexGrades.", StringComparison.Ordinal) && !_expectedWarnings.Any(warning => IsWarning(line, warning)))).ToList();
        Assert.True(problems.Count == 0, "The app logged errors or warnings:\n" + string.Join('\n', problems));
    }

    /// <summary>
    /// Expects the app to log this warning once, because the test makes it refuse something. Call it once per refusal: a
    /// missing warning and one too many both fail the test.
    /// </summary>
    public void ExpectWarning(string message) => _expectedWarnings.Add(message);

    private static bool IsWarning(string line, string message) =>
        line.Contains("[WRN] NexGrades.", StringComparison.Ordinal) && line.Contains(message, StringComparison.Ordinal);

    /// <summary>Saves a screenshot of the app window as <c>&lt;theme&gt;-&lt;language&gt;-&lt;name&gt;.png</c>.</summary>
    public void Screenshot(string name)
    {
        var handle = (IntPtr)Window.Current.NativeWindowHandle;
        Assert.True(NativeMethods.GetWindowRect(handle, out var area), "The window has no bounds.");
        Screen.SaveWhenStill(area, Path.Combine(ArtifactDirectory, $"{Variant}-{name}.png"));
    }

    /// <summary>Gives the window another size, for a test of a layout in a small window.</summary>
    public void Resize(int width, int height) => Assert.True(
        NativeMethods.SetWindowPos((IntPtr)Window.Current.NativeWindowHandle, NativeMethods.TopMost, 0, 0, width, height, 0),
        "The window could not be resized.");

    /// <summary>The text of the settings file the app reads and writes, or an empty string while it cannot be read.</summary>
    public string ReadSettings()
    {
        try
        {
            return File.ReadAllText(SettingsPath);
        }
        catch (IOException)
        {
            // The app is replacing the file.
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_process is { } process)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(TimeSpan.FromSeconds(10));
            }

            process.Dispose();
            _process = null;
        }

        try
        {
            // A killed process may hold its files for a moment.
            Wait.Until("the temporary folder to be removable", TryRemoveDirectory, TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            // Left in the temp folder; it holds synthetic data only and must not hide the test result.
        }
    }

    private bool TryRemoveDirectory()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Start(bool onboarding)
    {
        _ = NativeMethods.SetProcessDPIAware();

        var settings = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["theme"] = Variant.Theme,
            ["language"] = Variant.Language,
            ["autoCheckForUpdates"] = false,
        };
        if (!onboarding)
        {
            settings["onboardingState"] = "Dismissed";
        }

        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings));
        Launch();
    }

    /// <summary>
    /// Closes the window as a user does, waits until the app has ended by itself and starts it again on the same
    /// database and settings.
    /// </summary>
    public void Restart()
    {
        var process = _process ?? throw new InvalidOperationException("The app is not started.");
        ((WindowPattern)Window.GetCurrentPattern(WindowPattern.Pattern)).Close();
        Wait.Until("the app to end after its window was closed", () => process.HasExited);
        Assert.Equal(0, process.ExitCode);
        process.Dispose();
        _process = null;
        _window = null;
        Launch();
    }

    private void Launch()
    {
        var appPath = AppPath();
        var start = new ProcessStartInfo(appPath) { UseShellExecute = false, WorkingDirectory = _directory };
        start.Environment["DOTNET_ENVIRONMENT"] = "Development";
        start.Environment["ConnectionStrings__sqlite"] = $"Data Source={DatabasePath}";
        start.Environment["Settings__FilePath"] = SettingsPath;
        _ = start.Environment.Remove("OTEL_EXPORTER_OTLP_ENDPOINT");
        _process = Process.Start(start) ?? throw new InvalidOperationException($"{appPath} did not start.");
        _starts++;

        _window = Wait.Until("the main window", FindMainWindow, StartTimeout);
        Assert.True(File.Exists(DatabasePath), "The app did not use the throwaway database.");

        // A fixed place and size: screenshots are comparable and the window fits the runner's 1024 x 768 screen.
        var handle = (IntPtr)_window.Current.NativeWindowHandle;
        Assert.True(NativeMethods.SetWindowPos(handle, NativeMethods.TopMost, 0, 0, WindowWidth, WindowHeight, 0), "The window could not be placed.");
        _ = NativeMethods.SetForegroundWindow(handle);
    }

    private static string AppPath()
    {
        var configured = Environment.GetEnvironmentVariable("NEXGRADES_APP_PATH");
        var path = !string.IsNullOrWhiteSpace(configured)
            ? configured
            : typeof(AppSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .First(a => string.Equals(a.Key, "NexGradesAppPath", StringComparison.Ordinal)).Value!;
        path = Path.GetFullPath(path);
        return File.Exists(path) ? path : throw new FileNotFoundException("The app is not built.", path);
    }

    private AutomationElement? FindMainWindow()
    {
        var process = _process!;
        if (process.HasExited)
        {
            throw new InvalidOperationException($"The app exited during startup with code {process.ExitCode}.");
        }

        var windows = AutomationElement.RootElement.FindAll(
            TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
        foreach (AutomationElement window in windows)
        {
            // The standard dialog class: the startup failure box of the app or of the .NET host.
            if (string.Equals(window.Current.ClassName, "#32770", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"The app shows a message box instead of its window: {window.Current.Name}");
            }

            // The window title is the product name in every language.
            if (string.Equals(window.Current.Name, "NexGrades", StringComparison.Ordinal))
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>
    /// The log lines written since this session started. The log folder cannot be moved, so another copy of the app
    /// running at the same time would add its lines.
    /// </summary>
    private List<string> ReadLog()
    {
        var lines = new List<string>();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexGrades", "logs");
        if (!Directory.Exists(folder))
        {
            return lines;
        }

        foreach (var file in new DirectoryInfo(folder).GetFiles("nexgrades-*.log").OrderBy(f => f.LastWriteTimeUtc))
        {
            var inRun = false;
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                // Every entry starts with a 30-character timestamp; lines without one belong to the entry before.
                if (line.Length >= 30 && DateTimeOffset.TryParseExact(line[..30], "yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
                {
                    inRun = timestamp >= _started;
                }

                if (inRun)
                {
                    lines.Add(line);
                }
            }
        }

        return lines;
    }

    /// <summary>Best effort: a failure here must not replace the failure of the test.</summary>
    private void SaveFailureArtifacts()
    {
        var prefix = Path.Combine(ArtifactDirectory, $"failure-{_testName}-{Variant}");
        TrySave(() => Screen.SaveWhenStill(Screen.Bounds, prefix + ".png"));
        TrySave(() => File.WriteAllLines(prefix + ".log", ReadLog()));
        TrySave(() => File.WriteAllText(prefix + ".tree.txt", DescribeTree()));
    }

    private static void TrySave(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"An artifact of the failure could not be saved: {ex}");
        }
    }
}
