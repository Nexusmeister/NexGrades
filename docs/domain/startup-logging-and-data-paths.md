# Startup, logging and data paths

This page covers where the database and the log files live, what the App does at startup, what happens when
startup fails, and how telemetry and privacy fit in. `StartupSequence` runs the startup steps in a fixed order, and
`HostStartupSteps` does the work of each step on the application host.

## Database location

- In `Development`, the App reads its connection string from `ConnectionStrings:sqlite`. The Aspire AppHost
  supplies it. Running `NexGrades.App` on its own in Development needs that value from user secrets. Without
  it the App fails to start rather than fall back to the real per-user database, so a development build never
  touches the teacher's data.
- Outside Development the database defaults to `%LOCALAPPDATA%\NexGrades\app.db`. `IAppDataPaths` provides
  the paths.
- A `sqlite` key in configuration still overrides that location outside Development.
- On startup a legacy `app.db` next to the executable or in the working directory is moved to the per-user
  location once, by `LegacyDatabaseRelocator`. This happens only when there is no override, after
  `IAppDataPaths.EnsureCreated()` and before migrations. It never overwrites an existing target, and it
  accepts only an SQLite file that mentions the EF migrations history table.

## Startup sequence

`Program.Main` runs first (see the end of this section). Then `App.OnStartup` in `App.xaml.cs` creates a
`StartupSequence` with a `HostStartupSteps` and awaits its `RunAsync`. The steps run in this order. One `try` covers
all of them, including creating the host, so a failure at any point is reported once, through
`HostStartupSteps.ReportFailure`.

1. Create the host (`CreateHost`). File logging and the crash handlers come first (`AddAppLogging`), then the
   OpenTelemetry providers (`AddServiceDefaults`), then the services (`AddShell`, `AddDomain`, `AddFeatures`) and the
   database registration (`AddDatabase`).
2. Initialize diagnostics (`InitializeDiagnostics`). Write the startup lines to the log, create the telemetry
   listeners (`InitializeTelemetry`) and start the `App.Startup` activity. A failure to set telemetry up is logged and
   the App runs without it; it is not a startup failure. This step is synchronous, so the activity stays the current
   one for the steps after it.
3. Initialize the language (`InitializeLanguageAsync`). `AppLanguageService.InitializeAsync` reads the saved language
   and resolves the cultures. It never throws.
4. Apply the language (`ApplyLanguage`). `UiCultureApplier.Apply` makes those cultures the process cultures, and the
   step logs when the WPF language default could not be overridden. Both language steps run before anything formats a
   date or reads a text. The apply step is synchronous on purpose: `CultureInfo.Current*` is async-local, so a change
   made inside an async method is reverted when that method returns. See
   [UI text and localization](ui-text-and-localization.md#startup-order).
5. Relocate a legacy database (`RelocateLegacyDatabase`), when there is no database override.
6. Migrate the database (`MigrateDatabaseAsync`) through `StartupDatabaseMigrator`, which first applies a pending
   database reset, before any connection opens the file. If a reset is scheduled, the database is removed and the
   migration then creates an empty one. A reset is abandoned, and the start goes on with the data kept, when the file
   is still in use before it is moved, or when a database file already exists next to a leftover renamed file. The
   outcome is recorded in `StartupResetOutcome`. The user is told about an abandoned reset once the window opens (see
   below). Only a file that cannot be deleted after the rename fails the start. See
   [Reset database](updates-backups-and-settings.md#reset-database). After an applied reset,
   `StartupDatabaseMigrator` sets `OnboardingState` back to `NotStarted`, so the [first-start onboarding](onboarding.md)
   can be offered again. A failure to write the state does not stop the start.
   The migrator then calls `DatabaseMigrationService`, which first runs the [version fence](#version-fence), then
   applies the pending migrations, taking the backup first when one is needed (see
   [Updates, backups and settings](updates-backups-and-settings.md)).
7. Ensure the Active year (`EnsureActiveYearAsync`). `SchoolYearService.EnsureActiveYearAsync` bootstraps an `Active`
   school year if none exists. See [School year lifecycle](school-year-lifecycle.md).
8. Apply the saved theme (`ApplyThemeAsync`), then start the host (`StartHostAsync`), which shows the window.
9. Record the success (`RecordSuccess`). It sets the outcome tag on the `App.Startup` activity and records the startup
   duration.

The database scope that step 6 creates is released in a `finally` after the host has started or failed
(`ReleaseDatabaseScopeAsync`). `EndStartupActivity` ends the activity in every case.

When the window opens Home, `ApplicationHostService` first calls `AbandonedResetNotice.ShowIfAbandonedAsync`. It shows
the notice when a reset was abandoned and waits until the user closes it (see
[Reset database](updates-backups-and-settings.md#reset-database)). Then it calls
`OnboardingCoordinator.OfferIfDueAsync`. The onboarding opens only when its state is `NotStarted` and the grade book is
empty. A failed check means "not due" and never fails the start. See [First-start onboarding](onboarding.md).

Migrations run before the bootstrap, so the year is created in a migrated database. On exit, `App.OnExit` stops and
disposes the host, then calls `SqliteConnection.ClearAllPools()` so the database file is released, and only then starts
a requested restart (see [Restart now](updates-backups-and-settings.md#restart-now)). `Program.Main` hands its arguments
to `Program.Start`, which runs `VelopackApp.Build().Run()` before `App` is created. It handles the installer's hook
arguments and returns on a normal start. `Program.Start` takes the hook handler and the application as parameters, so
a test can check that the hooks run first.

## Version fence

The app refuses to open a database that a newer version has used. `DatabaseMigrationService` reads the applied
migrations and throws `DatabaseNewerThanAppException` when one of them is not among the migrations this version knows.
All versions share one database, and an older version would otherwise find nothing pending, start, and read the newer
data without knowing what it means.

The order within startup is:

1. A scheduled [database reset](updates-backups-and-settings.md#reset-database) is applied. It comes first, so a reset
   that was already scheduled still gets the user out of this state. It replaces the file with an empty one and has a
   verified backup.
2. The fence. It only reads the migrations history, so the database file stays as it is.
3. The pre-migration backup and the migration. A refused start takes no backup, so it cannot push an older backup out
   of the backup folder.
4. The school year bootstrap and everything after it.

`LastRunVersion` is not stored on a refused start. A reset that is abandoned in step 1 (for example because its backup
is gone) keeps the data, so the fence then refuses it. The abandoned-reset notice is not shown, because the window
never opens.

The fence sees migrations only. A column must therefore not ship before the code that understands it. Versions released
before the fence existed do not have it. A developer who switches from a branch with a new migration back to another
branch is stopped as well, and deletes the development database; there is no exception for Development.

A development database from before August 2026 holds migration ids that were removed when the schema was replaced
(`AddStudent`, `AddClasses`, `AddSubjects`, `AddClassIdToStudent`). It is refused with the same message, although
nothing newer used it. No release ever had these migrations, and such a database already failed to start. Delete it.

## Startup failures

A failure at any step (host creation, configuration, database path, applying a scheduled database reset, the version
fence, pre-migration backup, migration, host start) is logged at Critical, shown once in a message box, and ends the process
with exit code 1. `StartupSequence` catches it and calls `HostStartupSteps.ReportFailure`, which hands the exception to
`StartupFailureHandler`. The box never shows the exception text. It names the log folder only when the file logger was
created. The handler guards everything that can throw, so the box and the exit always happen.

The box text comes from the resources, so it is in the language of the app: the language applied in step 4 of the
startup sequence, or the Windows language for a failure that comes before it. The log entry stays in English. See
[UI text and localization](ui-text-and-localization.md).

CI checks on every run that the app starts cleanly; see [Smoke start gate](../releasing.md#smoke-start-gate).

## Log files

Log files go to `%LOCALAPPDATA%\NexGrades\logs\` (`IAppDataPaths.LogDirectory`) in every environment, and the
database override does not move them.

- One file per day, `nexgrades-yyyyMMdd.log`. It rolls to `nexgrades-yyyyMMdd_001.log` when it reaches
  `Logging:File:MaxFileSizeMegabytes` (3 by default).
- `Logging:File:RetainedFileCount` (14 by default) files are kept.
- An unparseable value in `Logging:File` falls back to its default. A value below 1 is raised to 1.
- `Logging:LogLevel` and `Logging:File` in `NexGrades.App/appsettings.json` configure this, and
  `appsettings.Development.json` overrides the levels only.
- The AppHost's own `appsettings*.json` configure the AppHost, not the App.
- If the log folder cannot be used, the App runs without a file log.

See [0003: Application logging](../decisions/0003-application-logging.md).

## Telemetry

To see logs, metrics and traces live, run the AppHost and open the Aspire dashboard at the URL it prints.
Running `NexGrades.App` on its own exports nothing unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set. See
[0002: Telemetry and privacy](../decisions/0002-telemetry-and-privacy.md).

## Privacy

NexGrades holds pupils' names, grades and notes, which is personal data about minors. Logs, metrics and
traces are another way for that data to leave the database, so they never carry names, grades, notes, record
ids or other record content, in a message, tag or metric dimension. Tag keys come only from
`NexGradesTelemetry`.

The file log is local and keeps more than telemetry does, so it redacts the messages of Domain exceptions,
which name record ids and values. Paths, which carry the Windows user name, are logged only under the
`NexGrades.Local.Startup` category, which the OpenTelemetry provider does not export. The reasoning is in
[0002: Telemetry and privacy](../decisions/0002-telemetry-and-privacy.md) and
[0003: Application logging](../decisions/0003-application-logging.md).

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.App/Storage/IAppDataPaths.cs`
- `NexGrades.App/Storage/AppDataPaths.cs`
- `NexGrades.App/Storage/LegacyDatabaseRelocator.cs`
- `NexGrades.App/Program.cs` (`Main`, `Start`)
- `NexGrades.App/App.xaml.cs` (`OnStartup`, `OnExit`)
- `NexGrades.App/Infrastructure/StartupSequence.cs`
- `NexGrades.App/Infrastructure/IStartupSteps.cs`
- `NexGrades.App/Infrastructure/HostStartupSteps.cs`
- `NexGrades.App/Extensions/HostBuilderExtensions.cs`
- `NexGrades.App/Infrastructure/StartupFailureHandler.cs`
- `NexGrades.App/Infrastructure/StartupDatabaseMigrator.cs`
- `NexGrades.App/Infrastructure/StartupResetOutcome.cs`
- `NexGrades.App/Infrastructure/DatabaseResetFailedException.cs`
- `NexGrades.Data/Services/DatabaseMigrationService.cs`
- `NexGrades.Data/Services/DatabaseNewerThanAppException.cs`
- `NexGrades.App/Shell/AbandonedResetNotice.cs`
- `NexGrades.Domain/Maintenance/DatabaseResetService.cs`
- `NexGrades.App/Localization/AppLanguageService.cs`
- `NexGrades.App/Localization/UiCultureApplier.cs`
- `NexGrades.App/Logging/FileLogging.cs`
- `NexGrades.App/Logging/FileLoggingOptions.cs`
- `NexGrades.App/Shell/ApplicationHostService.cs`
- `Aspire/NexGrades.ServiceDefaults/ServiceDefaultsExtensions.cs`

## Related

- [School year lifecycle](school-year-lifecycle.md)
- [Closed-year lock and audit](closed-year-lock-and-audit.md)
- [0001: Encryption at rest for the database](../decisions/0001-encryption-at-rest.md)
- [0002: Telemetry and privacy](../decisions/0002-telemetry-and-privacy.md)
- [0003: Application logging](../decisions/0003-application-logging.md)
