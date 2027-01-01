# UI tests

`NexGrades.UiTests` drives the built `NexGrades.App` from outside through Windows UI Automation: it starts the
executable, finds the window of that process and uses it as a user would. It is the base for later end-to-end
scenarios. It does not replace the Domain and Data tests: business rules are tested there.

## What is covered

| Test | What it shows |
|---|---|
| `StartupTests` | The app starts and the main window shows the Home page. |
| `NavigationTests` | Every sidebar entry opens its page, in light and dark, English and German. |
| `OnboardingTests` | The first-start onboarding opens on an empty grade book and can be closed. |
| `CoreFlowTests` | A class, a subject and a student can be created through the forms and are listed afterwards. |
| `NestedCategoriesTests` | A category with grades is divided into subcategories on three levels. The grades stay in it, and the averages on the student page and the grade sheet are the hand-calculated ones. |

Every test also fails when the app ends during the test, when its log has no `starting on` line, or when it has an
`[ERR]` or `[FTL]` line or a `[WRN]` line of a `NexGrades.` category.

## Running

On Windows, from `src/NexGrades/`, in PowerShell:

```powershell
$env:NEXGRADES_UI_TESTS = '1'
dotnet test NexGrades.UiTests
```

The tests open real windows on your desktop and keep them on top. Don't use the mouse or keyboard meanwhile, and
close other running copies of NexGrades: the log folder cannot be moved, so their lines would be checked too.

Without `NEXGRADES_UI_TESTS=1` nothing runs: `dotnet test` on the solution neither builds nor runs the project
(`dotnet build` on the solution does build it), and an IDE shows the tests as skipped. `dotnet test` prints that it
skipped them. The CI job fails when no test ran.

| Variable | Use |
|---|---|
| `NEXGRADES_UI_TESTS` | `1` turns the tests on. |
| `NEXGRADES_UI_ARTIFACTS` | Where screenshots and failure files go. Default: `ui-artifacts` next to the test assembly. |
| `NEXGRADES_APP_PATH` | Another `NexGrades.App.exe` to test. Default: the one built with the tests. |

## Isolation

Each test starts its own process with a new temp folder as database and settings location
(`ConnectionStrings__sqlite`, `Settings__FilePath`, `DOTNET_ENVIRONMENT=Development`, no OTLP endpoint), as the
[smoke start](../releasing.md#smoke-start-gate) does. It looks only at the windows of that process, stops only that
process and removes the folder. The app still writes its log to `%LOCALAPPDATA%\NexGrades\logs`. Tests don't run in
parallel, because they share one desktop. Use synthetic names only: screenshots and logs are uploaded.

## Screenshots and failures

A screenshot is named `<theme>-<language>-<page>.png`. It is a copy of the screen area of the window, taken once two
captures in a row are equal. A failed test also leaves `failure-<test>-<variant>.png` (the whole screen, so a message
box shows), `.log` (the app's log lines of that start) and `.tree.txt` (the UI Automation tree of the window).

## In CI

The `ui-test` job of `ci.yml` runs the tests on `windows-latest` on every push and pull request, and uploads the
screenshots and failure files as the artifact `ui-test-results` (kept for 5 days).

The release jobs **do not** need this job: UI automation depends on timing, a desktop session and the runner image,
and until it has proven stable a flaky run must not block a beta or a stable release. Revisit this after a few weeks
of runs on `dev` without a failure that had no real cause. A failing job still shows as a failed check on a pull
request.

A run started by hand (**Run workflow**, or `gh workflow run ci.yml --ref <branch>`) also prints one overview image of
all screenshots into the job log, for readers who cannot download artifacts. Save the lines between the
`BEGIN SCREENSHOT SHEET` and `END SCREENSHOT SHEET` markers, remove the timestamps and decode them:

```sh
gh api repos/<owner>/<repo>/actions/jobs/<job-id>/logs \
  | sed -n '/-----BEGIN SCREENSHOT SHEET-----/,/-----END SCREENSHOT SHEET-----/p' \
  | grep -v 'SCREENSHOT SHEET' | cut -d' ' -f2- | tr -d '\r' | base64 -d > sheet.jpg
```

## Extending

- Write a test with `[UiFact]`, or `[UiTheory]` with `[UiVariants]` to run it in every theme and language, and put
  the steps in `AppSession.Run`. `onboarding: false` starts with the onboarding dismissed.
- Find elements by their literal [automation id](design-system.md#accessibility). If one is missing, add it in the
  view under those rules. Don't find elements by visible text, which is localized. The exceptions are a button of a
  `ContentDialog`, which the library gives no id (`ClickDialogButton`), a text a control template draws, such as
  an empty state (`WaitForText`), and a control that repeats for every entry of a list, which is found by its accessible
  name within the named entry (`ClickInEntry`, `TypeInEntry`, `CheckEntry`).
- Use the methods of `AppSession` (`Element`, `Click`, `Type`, `Choose`, `WaitForRow`, `Screenshot`). They wait for
  their condition with a timeout. Add a method there for a new kind of control.
- Operate controls through their UI Automation patterns. `ClickWithMouse` is only for an element that offers none. The
  sidebar entries are the one case
  ([#362](https://github.com/Nexusmeister/NexGrades/issues/362)); switch them to a pattern once that is fixed.
- Never wait for a fixed time. Wait for what the step should cause (`Wait.Until`). The only pauses are between two
  polls of a condition and between two captures of a screenshot.
- A new sidebar page goes into `NavigationTests.Roots` with an element that only that page has, and into
  `WaitForContent` with what it shows once loaded. A failed load must not pass: a warning in the log fails the test,
  but a view model that swallows a failure without logging needs its own check.
- Read localized texts with `AppVariant.Text(key)`, never a literal.
- Fix the cause of a flaky test. Don't add retries.

## Why the Windows UI Automation client and not FlaUI

The tests use `System.Windows.Automation`, the client that ships with the Windows Desktop runtime.

| | Windows Desktop client | FlaUI (`FlaUI.UIA3` 5.0.0) |
|---|---|---|
| Licence | MIT (dotnet/wpf) | MIT, also its interop package |
| Maintenance | Ships and is serviced with .NET | One main maintainer; last release February 2025 |
| `net11.0-windows` | Native | Runs on its `net8.0-windows` build |
| Packages | None added | Adds FlaUI.Core, a UI Automation interop package and five older `System.*`/`Microsoft.Win32` packages to the audit and update load |
| API | Verbose; UIA2 era | Friendlier, with waiting and capture helpers, and UIA3 |

The tests need little: find by id, four control patterns and a screen copy. That is a small amount of code, and it is
all behind `AppSession`. If later scenarios need UIA3 features the built-in client lacks, FlaUI can replace it there.
