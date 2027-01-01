# Updates, backups and settings

This page covers the preferences file, the database backup taken before a migration, the self-update cycle and
the Velopack pack id. The reasoning for updates is in
[0004: Application updates](../decisions/0004-application-updates.md).

## Settings file

`settings.json` in `%LOCALAPPDATA%\NexGrades\` (`IAppDataPaths.SettingsFilePath`) holds the preferences kept
outside the database: the update preferences, the colour theme in `UserSettings.Theme`, and the app language in
`UserSettings.Language`. The theme and the language are stored by name. `JsonUserSettingsStore` reads and writes it as
`UserSettings`; a missing or unreadable file gives the defaults. `LastRunVersion` is the version that last started
against the default database, and it names the next backup. `OnboardingState` (`NotStarted`, `Completed` or
`Dismissed`) records how far the [first-start onboarding](onboarding.md) got. It is progress rather than a preference,
and a missing value means `NotStarted`.

The language is one of **System** (the default), **English** and **Deutsch**. It is stored as `System`, `English` or
`German`. The app reads it once at startup, before any text is shown, and a change applies after a restart. See
[UI text and localization](ui-text-and-localization.md#language-setting).

The file stays in that folder when the database is overridden with `sqlite`. The `Settings:FilePath` configuration
key (environment variable `Settings__FilePath`) moves only `settings.json` to another file. A relative path is
resolved against the working directory. It is empty in shipped builds and is meant for screenshots and tests. The
database and the log files do not move with it; use `sqlite` for the database.

The Theme card on the Settings page applies a choice at once and saves it here. Three choices exist: **System**
(the default) follows the Windows light or dark setting while the app runs, and **Light** and **Dark** always use
that theme. `AppThemeService` applies the saved theme during startup, before the main window is shown, so the
window does not open in the wrong theme. `WpfThemeApplier` wraps WPF-UI's `ApplicationThemeManager` and
`SystemThemeWatcher`; Light and Dark stop the watch. If the file cannot be read, the app starts in the System theme
and in the System language.
Saves run one after another in the order the choices were made, so the file ends with the last choice. If a choice
cannot be saved, it applies until the app closes, and a snackbar says so.

## Reset settings

The **Reset settings** button on the Settings page runs `SettingsResetService`. It returns the theme, the language,
the automatic update check and the beta channel to the `UserSettings` defaults: System, System, on and off. It writes
them in one `IUserSettingsStore.UpdateAsync` call that keeps only `LastRunVersion` and `OnboardingState`.

- The page asks for confirmation first. Cancelling changes nothing.
- Theme and language saves that are still running when the user confirms finish first, so they cannot overwrite the
  reset.
- After a successful write, the theme changes at once to System, and the page's sections reload from the file. The
  language is stored as System. If the running app uses another language, the restart notice shows, and
  [Restart now](#restart-now) applies it.
- A failed write changes nothing, neither in the file nor in the running app. A snackbar reports it.
- The database, the backups and the log files are not touched. `OnboardingState` is kept, because it is progress and
  not a preference. `LastRunVersion` is kept, because it names the next backup.

## Data folder

The **Save location** card on the Settings page shows the folder of the database file in use (`DatabaseLocation`), so
it is right with a `sqlite` override too, and **Open data folder** opens it in Explorer. The folder cannot be chosen,
and nothing is moved. The path is selectable text that wraps. A database that is not a file (in memory or a `file:`
URI) has no folder, and the card says so. The path carries the Windows user name, so the page shows it but no log
entry from the page holds it (see [Privacy](startup-logging-and-data-paths.md#privacy)).

## Backups

- Before a migration of an existing database (one with applied migrations), `DatabaseBackupService` copies the
  database with SQLite's online backup into `%LOCALAPPDATA%\NexGrades\backups`.
- The copy must pass the integrity check before it gets its final name. The check is `IDatabaseIntegrityCheck`. Its
  default, `SqliteQuickCheck`, runs `PRAGMA quick_check` and passes when SQLite answers `ok`. A failed check leaves no
  final backup, prunes nothing and changes nothing in the database, because the backup only reads it. The rejected
  copy stays as a `.tmp` file in the backup folder until the next backup attempt deletes it.
- `Backup:Directory` overrides the folder. With a `sqlite` override the folder is `backups` beside the overridden
  database.
- Files are named `app-yyyyMMdd-HHmmss-v<version>.db`, with `unknown` in place of the version when it is not
  known. The version is `LastRunVersion`, so a backup is tagged with the version that last started successfully
  and can be opened by it.
- Five backups are kept. The backup just written is always one of them, and so is the oldest backup tagged with
  the previous version (the pinned backup). The other kept backups are the newest of the rest.
- The pin stops repeated failed starts of a new version from rotating out the copy the previous version can open.
  Each failed start writes another backup with the same previous-version tag, and the pin keeps the oldest of them,
  which is the database as the previous version left it.
- The pin is used instead of skipping a backup after a failed start because the app stores no failure state:
  `LastRunVersion` changes only after a successful start, so nothing records that an earlier attempt failed.
  Skipping would need a new persisted flag. The pin needs only the file names, so it survives restarts and works
  on a copied folder.
- After a successful start, `LastRunVersion` names the new version and the pin moves to that version's backups.
  The older backups are then no longer pinned and are deleted by the normal rule.
- When no version is known, the pin applies to the oldest `unknown` backup.
- A failed backup stops startup before anything is migrated. When a migration fails after a backup, the startup
  dialog names the backup file.
- An attempt that was killed or failed can leave a half-changed schema (see
  [After a killed migration](startup-logging-and-data-paths.md#after-a-killed-migration)), and the backup of the next
  start is then a copy of that. `MigrationBackupMarker` therefore writes the path of the first backup to
  `<database>.migration-pending` before the migration starts. Later attempts keep the file and leave that backup out of
  the pruning, also when a reset backup of the same version is older and takes the pin. The marker is removed after a
  successful start or an applied reset. If it cannot be written, a warning is logged and the migration runs.
- The marker can be out of date: after a failed update, the teacher may go on working with an older version for weeks.
  Recommending the first backup would then cost everything entered since. `DatabaseBackupComparer` therefore compares it
  with the backup this start has just taken, and the result decides:

  | Result | Meaning | If the migration fails again |
  |---|---|---|
  | `SameSchema` | The schema and the applied migrations are the same, so nothing is half done | The new backup replaces the remembered one, and only it is named |
  | `SameRecords` | The schema changed, but every record is the same | The first backup is recommended, the new one is named as the current state |
  | `RecordsMayDiffer` | Something was entered, or this could not be ruled out | Both are named, neither is recommended, and the user is told what each one may lack |

  When two backups are named, each comes with its date. Records count as the same only when every table has the same
  rows in the old columns, and a new table or column holds nothing but default values. So a migration that rewrites
  records gives `RecordsMayDiffer`, which is the safe side.
- Nothing restores a backup automatically; `README.md` lists the manual steps.
- Backups hold pupil data, like the database (see
  [0001: Encryption at rest for the database](../decisions/0001-encryption-at-rest.md)).

## Reset database

The **Database** section of the Settings page removes all data and starts over with an empty grade book
(`DatabaseSettingsViewModel`). The running app holds the database file open, so the reset is scheduled first and
applied at the next start.

Flow:

1. The page opens `ResetDatabaseDialog`. Its confirm button is enabled only while the checkbox "I understand that all
   data in NexGrades is removed." is ticked. Cancelling changes nothing.
2. The current page is asked whether it may be left, as for leaving by the sidebar. If the user keeps editing, nothing
   happens.
3. `DatabaseResetCoordinator.ScheduleResetAsync` calls `DatabaseResetService.ScheduleResetAsync`. That takes a backup
   with `DatabaseBackupService`, into the same folder and with the same file name as the [backups](#backups) above;
   the copy must pass the same integrity check. If the backup fails, no marker is written, nothing is reset, and a
   snackbar says so.
4. The service writes the marker file `<database>.reset-pending` next to the database, for example
   `app.db.reset-pending`. It holds the full path of the backup. The marker is written to a temporary file and moved
   into place.
5. A dialog tells the user where the backup is. When it closes, `IAppRestarter.RequestRestart` restarts the app (see
   [Restart now](#restart-now)). The restart happens even if showing the dialog fails, because the reset is already
   scheduled.

At the next start, `StartupDatabaseMigrator` calls `DatabaseResetService.ApplyPendingResetWithReasonAsync` before
anything opens the database, and before the pre-migration backup. The result, with the reason for an abandoned reset,
is recorded in the singleton `StartupResetOutcome`:

- No marker: nothing happens.
- The marker is empty or unreadable, or names a backup that no longer exists: the reset is abandoned with the reason
  `BackupMissing`. The marker is removed, the data is kept, and a warning is logged.
- The database is renamed to `<database>.resetting`, trying up to 25 times 200 ms apart, because the old process may
  still be exiting. If the file is still in use after the last try, nothing was moved, and the reset is abandoned the
  same way, with the reason `FileInUse`: the marker is removed, the data is kept, and a warning is logged. The marker
  is not kept for a later start, because the app has no single-instance check, so a later start could delete data
  written after the backup.
- Once the rename has happened, `-wal`, `-shm` and `-journal` files are deleted, then the renamed file, and the marker
  last. Every step skips a file that is already gone, so a start after a crash finishes the job. The backup is not
  checked again at this point, because the data is already moved aside.
- A crash after the rename leaves `<database>.resetting` and the marker. If a database file exists again next to them
  (for example one placed by the legacy relocator), the reset is abandoned with the reason `DatabaseExists`: only
  `<database>.resetting` and the marker are deleted, and the database and its journal files are kept.
- If a file cannot be deleted after the rename, the start fails with `DatabaseResetFailedException`, a message box says
  the reset could not be finished, and the marker stays, so the next start resumes the reset. Nothing was migrated.
- An abandoned reset is shown once per start, after the main window opens. `ApplicationHostService` awaits
  `AbandonedResetNotice.ShowIfAbandonedAsync` before it offers the [first-start onboarding](onboarding.md). The dialog
  has only an OK button and says that the data is unchanged. Its text names the likely cause for the reason and points
  to Settings, Database, where the reset can be tried again. The text is one resource string per reason, in English and
  German. The warning in the log is still written. A failure to show the dialog is logged by exception type only, and
  the app carries on.

After an applied reset, `StartupDatabaseMigrator` also sets `OnboardingState` back to `NotStarted` in `settings.json`,
so the [onboarding](onboarding.md) can be offered again on the empty database. The other settings are kept. A failure
to write the state is logged and does not stop the start. An abandoned reset leaves the state alone.

The normal migration then creates an empty database and `SchoolYearService.EnsureActiveYearAsync` creates the Active
school year, as on a first run. See [Startup, logging and data paths](startup-logging-and-data-paths.md).

What stays: `settings.json` (theme, language, update preferences and `LastRunVersion`), earlier backups and the log
files. Only `OnboardingState` in `settings.json` changes, back to `NotStarted`. The backup made for the reset is kept
like any other, so it counts toward the five backups and can be rotated out later. To get the data back, follow the
manual restore steps in `README.md`.

Availability: `DatabaseResetCoordinator.IsAvailable` is true only for a database that is a file and has a backup
folder. Otherwise (for example an in-memory database) the page shows a notice instead of the button.

Reuse: the [first-start onboarding](onboarding.md) does not offer a database reset. It only reads whether the grade book
is empty, so the reset stays in the Database section of the Settings page. The only caller of
`DatabaseResetCoordinator.ScheduleResetAsync` is `DatabaseSettingsViewModel`.

The reset replaces the whole database file, which is separate from the rule that nothing is deleted inside it. See
[Closed-year lock and audit](closed-year-lock-and-audit.md#deletes).

## Updates

- `UpdateCoordinator` (`NexGrades.App/Updates/`) runs the update cycle. It stays inactive, and makes no network
  request, unless the app runs from a Velopack install, so development, the AppHost and the tests never check for
  updates.
- The feeds come from `Updates:Repository` in `NexGrades.App/appsettings.json`. The stable channel reads the
  release marked latest. The beta channel reads GitHub pre-releases and is checked only when `ReceiveBetaUpdates`
  is on.
- `Updates:SourceOverride`, a local folder or an http(s) URL, replaces the feed for every channel. It is empty in
  shipped builds and is meant for testing a locally packed version.
- With `AutoCheckForUpdates` on, a check runs about ten seconds after startup.
- A downloaded update is installed when the app exits, or at once when the user chooses Restart now in the main
  window's notice.
- Both ask the current page whether it may be left, as leaving it by the sidebar would. If the page holds unsaved
  input and the user keeps editing, the app stays open and the update waits for the next exit or Restart now. A
  confirmed close still installs the update on exit.
- The Settings page shows the version and both preferences and runs a manual check. Its Restart now is the notice's
  command, so it asks the page first too.
- `Program.Main` runs `VelopackApp.Build().Run()` before `App` is created; it handles the installer's hook
  arguments and returns on a normal start.

### No way back to an older version

An update never goes back to an older version, and a database that a newer version has migrated cannot be opened by an
older one: see the [version fence](startup-logging-and-data-paths.md#version-fence). This applies to a portable copy
kept in an old folder, or a stable version installed after a beta. The refused app does not check for updates, so the
version used last, or a newer one (which may be a beta), has to be installed by hand. The other way back is to restore a backup made before the newer version
migrated the database, which loses what was entered since.

## Restart now

The language section of the Settings page shows **Restart now** below its restart notice
(`LanguageSettingsViewModel.RestartNowAsync`). The button asks the current page first, as leaving by the sidebar
would, through `PageNavigator.ConfirmExitAsync`. If the page keeps the user there, the app stays open. Otherwise
`AppRestarter.RequestRestart` asks `UpdateCoordinator.RequestRestartOnExit` to restart the app and begins a normal
shutdown. The update notice's Restart now does the same, but it starts no process itself.

`App.OnExit` then works in this order:

1. `UpdateCoordinator.ApplyPendingOnExit` runs first. If a downloaded update is handed to the updater, the updater
   installs it and starts the app again, so `AppRestarter` starts nothing. No second process is started.
2. Otherwise the host is stopped and disposed.
3. `SqliteConnection.ClearAllPools()` closes the pooled SQLite connections, which keep the database file open after
   the host is gone. A restart for a [database reset](#reset-database) needs the file released.
4. Last, `AppRestarter.LaunchRequestedProcess` starts `Environment.ProcessPath` with the same arguments as the
   running process, so the saved language applies. The new process starts only after this one has disposed the
   host. If the executable path is unknown, a warning is logged and nothing starts. A failed start of any kind is
   caught and logged with the exception type only, on a best-effort basis: logging is already shut down at this
   point, so the entry may be lost, and the app simply closes.

Without a restart request, `LaunchRequestedProcess` starts nothing. The app has no single-instance check. If one is
added, its mutex must be released before step 4, or the new process would find the old one still running.

## Velopack pack id

`NexGradesPackId` in `NexGrades.App.csproj` (`NexGrades.App`) is the id the release packs with, and the app
carries it as the `VelopackPackId` assembly metadata. Velopack installs to `%LOCALAPPDATA%\<packId>` and deletes
that folder on uninstall, so the id differs from the data folder `%LOCALAPPDATA%\NexGrades`, and
`New-ReleaseAsset.ps1` refuses that name. Changing the id would leave installed apps unable to find their updates.

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Domain/Maintenance/DatabaseBackupService.cs`
- `NexGrades.Domain/Maintenance/MigrationBackupMarker.cs`
- `NexGrades.Domain/Maintenance/DatabaseBackupComparer.cs`
- `NexGrades.Domain/Maintenance/DatabaseBackupComparison.cs`
- `NexGrades.Domain/Maintenance/IDatabaseIntegrityCheck.cs`
- `NexGrades.Domain/Maintenance/SqliteQuickCheck.cs`
- `NexGrades.Domain/Maintenance/DatabaseResetService.cs`
- `NexGrades.Domain/Maintenance/DatabaseResetOutcome.cs`
- `NexGrades.Domain/Maintenance/DatabaseResetResult.cs`
- `NexGrades.Domain/Maintenance/DatabaseResetAbandonReason.cs`
- `NexGrades.App/Infrastructure/DatabaseResetCoordinator.cs`
- `NexGrades.App/Infrastructure/DatabaseResetFailedException.cs`
- `NexGrades.App/Infrastructure/StartupSequence.cs`
- `NexGrades.App/Infrastructure/IStartupSteps.cs`
- `NexGrades.App/Infrastructure/HostStartupSteps.cs`
- `NexGrades.App/Infrastructure/StartupDatabaseMigrator.cs`
- `NexGrades.App/Infrastructure/StartupResetOutcome.cs`
- `NexGrades.App/Shell/AbandonedResetNotice.cs`
- `NexGrades.App/Shell/ApplicationHostService.cs`
- `NexGrades.App/Infrastructure/DatabaseLocation.cs`
- `NexGrades.App/Features/Settings/DatabaseSettingsViewModel.cs`
- `NexGrades.App/Features/Settings/ResetDatabaseDialog.xaml`
- `NexGrades.App/App.xaml.cs` (`OnExit`)

## Related

- [Startup, logging and data paths](startup-logging-and-data-paths.md)
- [0001: Encryption at rest for the database](../decisions/0001-encryption-at-rest.md)
- [0004: Application updates](../decisions/0004-application-updates.md)
- [Releasing](../releasing.md)
