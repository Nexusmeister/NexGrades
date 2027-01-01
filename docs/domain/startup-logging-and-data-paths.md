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
   The migrator then calls `DatabaseMigrationService`, which first runs the [version fence](#version-fence). When
   migrations are pending, it makes sure that no other instance is migrating (see
   [Interrupted and concurrent migrations](#interrupted-and-concurrent-migrations)), and then applies them, taking the
   backup first when one is needed (see [Updates, backups and settings](updates-backups-and-settings.md)).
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
3. When migrations are pending, the wait for other instances (see
   [below](#interrupted-and-concurrent-migrations)). The fence runs again after it, because another instance may have
   migrated the database in the meantime.
4. The pre-migration backup and the migration. A refused start takes no backup, so it cannot push an older backup out
   of the backup folder.
5. The school year bootstrap and everything after it.

`LastRunVersion` is not stored on a refused start. A reset that is abandoned in step 1 (for example because its backup
is gone) keeps the data, so the fence then refuses it. The abandoned-reset notice is not shown, because the window
never opens.

The fence sees migrations only. A column must therefore not ship before the code that understands it. Versions released
before the fence existed do not have it. A developer who switches from a branch with a new migration back to another
branch is stopped as well, and deletes the development database; there is no exception for Development.

A development database from before August 2026 holds migration ids that were removed when the schema was replaced
(`AddStudent`, `AddClasses`, `AddSubjects`, `AddClassIdToStudent`). It is refused with the same message, although
nothing newer used it. No release ever had these migrations, and such a database already failed to start. Delete it.

## Interrupted and concurrent migrations

The app can be killed during a migration (power cut, task manager, logoff), and it has no single-instance check, so a
second instance can start during one. EF Core handles neither: it commits a row into `__EFMigrationsLock` before it
migrates and deletes it afterwards. A killed process leaves the row, and the next migration waits for it without a
limit, with no window open (issue 376). `DatabaseMigrationService` therefore does this before the backup. Apart from the
first read, it does so only when migrations are pending:

- **One instance at a time.** `MigrationGate` opens `<database>.migration-lock` exclusively and holds it during the
  backup and the migration. The operating system closes the file when a process ends, however it ends, so a killed
  process does not block the next start. The file is deleted when it is closed. One left by a power cut is harmless.
- **A stale lock is removed.** `EfMigrationLock` deletes a leftover row when it can prove that nobody holds it. The proof
  is an exclusive lock on the database file (`PRAGMA locking_mode = EXCLUSIVE`). A process that holds EF Core's lock
  keeps its connection open, and in WAL mode every open connection holds a shared lock on the file, also between
  transactions. The same connection deletes the row, so nobody can come in between. The age of the row proves nothing
  and is not used. A warning is logged.
- **Outside WAL mode the proof is another one.** EF Core creates every database in WAL mode and a backup keeps it, but a
  database tool can change it. An idle connection then holds no lock. Windows opens a file without sharing only when
  nobody else has it open, so a lock row that was read before such an open has no owner. It cannot get a new one either,
  because EF Core takes the lock only when there is no row. Exactly that row, recognised by its timestamp, is deleted.
- **A lock that may be live is never removed.** This is the case when any other program has the database open: a second
  instance, an older version without the gate, or a database viewer.
- **A waiting or failed start keeps no connection open.** Connections are pooled, so the first read would leave one open.
  The instance that holds the gate would take it for the owner of the lock, and two starts after a kill would block each
  other. `DatabaseMigrationService` therefore clears the pool after each read and when it ends.
- **The wait is bounded.** One start waits 15 seconds in all, also when another program has locked the whole file, which
  SQLite alone would wait 30 seconds for. Then it fails with `DatabaseMigrationLockedException`, before any backup.
  The message says that another program uses the database and asks the user to close the other programs or to restart
  the computer. If the other instance finishes in time, this one finds nothing pending and starts. A program that locks
  the file only after this, during the backup or the migration, makes that step fail with its own message.
- **Only a sharing violation at the gate means another program.** If the gate file cannot be created for another reason,
  such as a full disk, the start fails at once with `DatabaseFolderNotWritableException` and its own message, and the
  cause is in the log. "Access denied" is retried for the 15 seconds first, because Windows also answers it while it
  deletes the gate file of the instance that just finished.
- **A process that is still ending is waited for.** When a process is killed on Windows, its file locks can go some
  milliseconds before its mapping of the `-shm` file does. The first connection in between gets an I/O error
  (`SQLITE_IOERR_TRUNCATE`), although nothing is wrong. The first read of a start and the lock check wait for the end of
  this, within the same 15 seconds. Only this error code is treated so; any other I/O error fails the start at once.

Without a leftover lock row, other open connections do not matter, so SQLite Web can stay open in development. An
up-to-date database is never checked: a row left by a process that was killed after its last migration stays until the
next migration.

One wait without a limit remains: an older version without the gate starts migrating between the check and the
migration of this one, and is killed. Starting the app again gets out of it.

### After a killed migration

The next start removes the lock, takes a new backup and repeats what is pending.

- **Migrations without a table rebuild** run in a transaction. SQLite rolls it back, the data is unchanged and the
  repeated migration succeeds. The same holds between two migrations.
- **A migration that rebuilds a table** (`AddForeignKey`, `AlterColumn`, `DropForeignKey` and others on SQLite) commits
  in several steps, because `PRAGMA foreign_keys` has no effect inside a transaction. A kill between two of them leaves
  the schema half changed. No record is lost, but the migration can neither go on nor start again: it fails, for example
  with "duplicate column name". Every later start fails the same way until a backup is restored. The start does not
  hang, and the message names the backup from before the first attempt (see
  [Backups](updates-backups-and-settings.md#backups)). Among the existing migrations only
  `AddAssessmentsAndGradeVoidedOn` does this.

**A new migration must not rebuild a table.** `NoTableRebuildMigrationTests` generates the SQL script of every
migration of the context and fails when one contains `ef_temp_`, the table EF Core copies into. The only exception is
`AddAssessmentsAndGradeVoidedOn`, which was released before the rule. Change the model so that SQLite can apply it in
place, for example with a new nullable column without a foreign key constraint. If a rebuild cannot be avoided, the
migration needs a way to survive a kill first (issue 381 describes one: migrate a copy of the database). The test sees
rebuilds that EF Core generates; it does not see other steps that leave a transaction, such as hand-written SQL that
rebuilds a table itself or `migrationBuilder.Sql(..., suppressTransaction: true)`, so check those in review.

## Startup failures

A failure at any step (host creation, configuration, database path, applying a scheduled database reset, the version
fence, a database in use by another program, a data folder that cannot be written, pre-migration backup, migration,
host start) is logged at Critical, shown once in a message box, and ends the process with exit code 1. `StartupSequence` catches it and calls `HostStartupSteps.ReportFailure`, which hands the exception to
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

### Failures a page reports

A view model that logs a failure it shows uses a fixed message and no record content. The levels are:

- **Information** for a rejected business rule, which is an expected answer and not a fault: School year actions,
  unlock and re-lock, a joined date and the class overview export.
- **Warning** for a rejected business rule on the grade sheet, the student's Grades tab, the grade categories of a
  class and the subject form.
- **Warning** for a failed read or save, for example of the overviews, the class page or the School year page.
- **Error** for a failed export (class overview, student notes), for a failed load of the grade sheet, the student's
  grades, the grade categories of a class or the subject form, and for an unexpected failure of a grade or lock change.

An export file that cannot be written is logged at Warning with the exception type only, because the exception text
names the file, and the file name carries the class or student name.

Not every failure that is shown is logged yet; saving a student, a note or a class are examples. Give a new one a log
message with a level from this list.

A failed load also stays visible on the page, so that an empty list, "no active school year" or an "everything is
ready" text is not mistaken for an answer.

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
- `NexGrades.Data/Services/DatabaseMigrationLockedException.cs`
- `NexGrades.Data/Services/DatabaseFolderNotWritableException.cs`
- `NexGrades.Data/Services/MigrationGate.cs`
- `NexGrades.Data/Services/EfMigrationLock.cs`
- `NexGrades.Data/Services/SqliteFileState.cs`
- `NexGrades.Domain/Maintenance/MigrationBackupMarker.cs`
- `NexGrades.Domain/Maintenance/DatabaseBackupComparer.cs`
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
