namespace NexGrades.Data.Services;

/// <summary>
/// Lets one instance of the app at a time take the pre-migration backup and migrate a database. It is an exclusively
/// opened file next to the database. The operating system closes that file when the process ends, however it ends, so
/// unlike EF Core's lock row a killed process never leaves the gate shut. A file left by a power cut is simply opened
/// again.
/// </summary>
internal sealed class MigrationGate : IDisposable
{
    /// <summary>The suffix of the gate file, appended to the database file name.</summary>
    internal const string FileSuffix = ".migration-lock";

    private readonly FileStream _file;

    private MigrationGate(FileStream file) => _file = file;

    /// <summary>Opens the gate for this process.</summary>
    /// <param name="databasePath">The full path of the database file; the file need not exist yet.</param>
    /// <returns>The gate, to be disposed after the migration.</returns>
    /// <exception cref="IOException">Another process holds the gate, or the folder does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written, or it is just being deleted by the process that held it.</exception>
    public static MigrationGate Enter(string databasePath) =>
        new(new FileStream(
            databasePath + FileSuffix,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.DeleteOnClose));

    /// <summary>
    /// Whether <see cref="Enter"/> failed because another process holds the gate. Any other error, such as a full disk,
    /// has nothing to do with another program.
    /// </summary>
    /// <param name="exception">What <see cref="Enter"/> threw.</param>
    public static bool IsHeldElsewhere(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // Windows: ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION as an HRESULT. Elsewhere .NET emulates the sharing
        // with flock, and the HRESULT is the errno: EWOULDBLOCK on Linux and on macOS.
        return OperatingSystem.IsWindows()
            ? exception.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
            : exception.HResult is 11 or 35;
    }

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();
}
