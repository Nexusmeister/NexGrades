# UI tests

`NexGrades.UiTests` drives the built `NexGrades.App` from outside through Windows UI Automation: it starts the
executable, finds the window of that process and uses it as a user would. It does not replace the Domain and Data
tests: every business rule is tested there. The scenarios here show that a teacher gets the result of the rule through
the real pages.

## What is covered

| Test | What it shows |
|---|---|
| `StartupTests` | The app starts and the main window shows the Home page. |
| `NavigationTests` | Every sidebar entry opens its page, in light and dark, English and German. Entries also open by the `Invoke` pattern, the mouse and the keyboard, the selected entry follows the page, and leaving unsaved input asks first. Only the entry of the open page is drawn as highlighted, also after the Home page opened the School year page. What lies behind a dialog is not offered to UI Automation, and Back does nothing meanwhile. |
| `OnboardingTests` | The first-start onboarding opens on an empty grade book and can be closed. |
| `CoreFlowTests` | A class, a subject and a student can be created through the forms and are listed afterwards. |
| `Grades/` | Grades, assessments, final grades and exemption on the grade sheet and the student page; see the [scenarios](#scenarios-of-a-school-year) G1 to G24. |
| `SchoolYears/` | The end of a school year, the rollover of its classes, and reading, unlocking and correcting the closed year; see the scenarios Y2 to Y9 and C1 to C4. The bar of a closed year also by keyboard, in light and dark, English and German. |

Every test also fails when the app ends during the test, when its log has no `starting on` line, or when it has an
`[ERR]` or `[FTL]` line or a `[WRN]` line of a `NexGrades.` category. A test that makes the app refuse something names
the warning it expects with `ExpectWarning`, once per refusal.

## Scenarios of a school year

What a teacher does over a school year, with the result the domain rules demand. The expected results come from the
pages of this folder, not from what the app shows, so a difference is a defect: it gets an issue, and no test accepts
it. [#374](https://github.com/Nexusmeister/NexGrades/issues/374) tracks the work.

Status: **automated** names the test, **open** has no UI test yet, **manual only** cannot be tested reliably from
outside. **Blocked** names the issue of the defect that keeps the test out; add the test with the fix.

### Start of the year: classes, subjects and students

| Id | The teacher | Expected | Status |
|---|---|---|---|
| S1 | starts the app for the first time | An Active year from August to July that contains today, and the [first steps](onboarding.md), which can be left | the first steps automated: `OnboardingTests`; the dates of the year open |
| S2 | creates a class, a subject and a student through the first steps | All three exist and belong together; the first steps are not offered again | open |
| S3 | creates a class, a subject and a student through the forms | Each is listed afterwards | automated: `CoreFlowTests` |
| S4 | enters a class name of 21 characters, or an empty one | It cannot be saved; 20 characters can | open |
| S5 | gives a subject weights that do not total 100, or archives its last category | The form names the problem and Save is disabled | open |
| S6 | archives and restores a grade category of a subject | It does not count towards the 100 and comes back with its name and weight; classes that already have the subject keep their weights | open |
| S7 | assigns subjects to a class, unassigns one without grades and assigns it again | It disappears and comes back with its categories; a subject with grades offers no "Unassign" | open |
| S8 | changes the weights of one class's subject | Only this class's averages change, not the subject's template | open |
| S9 | changes the joined date to a day outside the school year, or not before the day the student left | It is refused and the typed date stays; the first and last day of the year are accepted | open |
| S10 | renames a student or a class of this year | The new name shows everywhere | open |
| S11 | leaves a form with unsaved input by Cancel, the sidebar, Back or closing the window | The app asks; "Keep editing" keeps the input | open |

### During the year: grades

| Id | The teacher | Expected | Status |
|---|---|---|---|
| G1 | enters grades on the grade sheet | Averages and proposal follow at once: category mean, then the weighted mean of the categories that have a grade; still there after reopening | automated: `GradeEntryTests` |
| G2 | enters grades whose average is exactly 2.495 | 2.50 and proposal 3; 2.49 proposes 2 | automated: `GradeEntryTests` |
| G3 | looks at a student or category without grades | No average and no proposal, not zero | automated: `GradeEntryTests` |
| G4 | types something that is no grade, or presses Escape | The cell is marked and keeps the text, the saved grade still counts; Escape restores the saved grade | automated: `GradeEntryTests` |
| G5 | leaves the sheet with a marked cell | The app asks; "Keep editing" keeps the text, "Discard" the saved grade | automated: `GradeEntryTests` |
| G6 | leaves the sheet while a cell is still being edited | A valid grade is saved; for anything else the app asks | automated: `GradeEntryTests` |
| G7 | empties a cell, or voids a grade in the details | The grade no longer counts; "Show voided grades" shows it, read-only | automated: `GradeVoidingTests`, with voided grades hidden and shown |
| G8 | restores a voided grade | It counts again | automated: `GradeVoidingTests` |
| G9 | restores a voided grade after grading the same assessment again | Refused: one active grade per student and assessment | automated: `StudentGradesTests` |
| G10 | adds an assessment to a category | A new, empty column in that category; its grades count there | automated: `AssessmentTests` |
| G11 | changes title and date of an assessment | Its grades stay and move to the new date | automated: `AssessmentTests` |
| G12 | voids an assessment | The app asks; then its grades no longer count and the column is hidden | automated: `AssessmentTests` |
| G13 | restores an assessment | Its grades count again, except those voided themselves | automated: `AssessmentTests` |
| G14 | dates an assessment outside the school year | It is refused | automated: `AssessmentTests` |
| G15 | leaves the sheet with a title typed into the form for a new assessment or for changing one, or opens the form of another assessment | The app asks; "Keep editing" keeps the title | automated: `AssessmentFormTests` |
| G16 | types a final grade over the proposal | The override counts and says what was proposed; the proposal still follows the grades; "2-" is refused | automated: `FinalGradeTests` |
| G17 | empties the final grade | The proposal counts again | automated: `FinalGradeTests` |
| G18 | exempts a student from a subject, or records that a student left | The app offers a way to do it | **blocked** by [#387](https://github.com/Nexusmeister/NexGrades/issues/387) |
| G19 | looks at an exempt student | No averages, no proposal, no final grade, no input; the grades from before are listed on the student page | automated with an exemption from the database: `ExemptStudentTests` |
| G20 | adds, changes, voids and restores a single grade on the student page | Same averages as on the grade sheet, which lists it under "other grades" | automated: `StudentGradesTests` |
| G21 | enters a grade for a day before the student joined, or on or after the day the student left | The cell takes no input; the day of joining counts, and a student who left can still get a final grade | automated with a leaving date from the database: `GradeEntryTests` |
| G22 | changes date, label and comment of a grade | They are stored; "Discard" brings the saved ones back; entering a grade in the same cell saves them too; a date changed by hand does not follow the assessment | automated: `GradeDetailsTests`. That selecting another cell drops unsaved details is kept as documented and open for the owner ([#385](https://github.com/Nexusmeister/NexGrades/issues/385), case 4), so no test covers it |
| G23 | adds two assessments to the same category in a row | Both are in that category | automated: `AssessmentFormTests` |
| G24 | voids an assessment while its form is open | The form closes | automated: `AssessmentFormTests` |

### During the year: notes and exports

| Id | The teacher | Expected | Status |
|---|---|---|---|
| N1 | writes, changes, archives and restores a note | An archived note is hidden and cannot be edited until it is restored | open |
| N2 | exports notes for a date range | The file has the notes from the first to the last day, both included, oldest first; archived ones only on request | open |
| N3 | exports the overview of a subject | One row per student with grades, averages in the format `0.00` and the final grade, marked when it is an override; no exempt student, no voided grade | open |
| N4 | exports from a closed year | It works without unlocking | open |

### End of the year

| Id | The teacher | Expected | Status |
|---|---|---|---|
| Y1 | is within 28 days of the end of the year | Home reminds of closing the year until it is closed; "Not now" hides the card until the next start | the reminder automated: `YearEndFlowTests`; "Not now" open |
| Y2 | creates the next year | Proposed one year later with the matching label; an overlap or a used label is refused; only one planned year | automated: `NextYearTests` |
| Y3 | changes the planned year | It is saved; unsaved edits ask first | automated: `NextYearTests` |
| Y4 | rolls a class forward under a new name | The old class keeps its name and grades; the new one has the students still enrolled, the subjects with the current templates and no grades | automated: `RolloverTests` |
| Y5 | archives a class instead | No class in the next year; students and grades stay | automated: `RolloverTests` |
| Y6 | checks what is unfinished | An undecided class blocks; missing grades and weights that do not total 100 only warn; each finding opens the place to fix it | each kind of finding automated: `CloseReadinessTests`, the undecided class in `RolloverTests`. "Open" is automated for a student without a grade and an undecided class; open for a subject without grades and for the weights, which the test corrects by way of the Classes page because of [#419](https://github.com/Nexusmeister/NexGrades/issues/419) |
| Y7 | stops halfway and continues after a restart | The flow resumes at the first unfinished step; nothing is done twice | automated: `RolloverTests` |
| Y8 | closes the year | The old year is Closed and the next one Active, in one step; its averages and final grades stay; the classes of the new year are shown | automated: `YearEndFlowTests` |
| Y9 | ends the year late, after the new one has begun, and enters a grade for the first day of the new year | It is saved: the students are in the class from that day | automated: `YearEndFlowTests` |

### After the year: corrections

| Id | The teacher | Expected | Status |
|---|---|---|---|
| C1 | opens grades, notes and classes of a closed year | Everything can be read, nothing changed | grades and classes automated: `ClosedYearTests`; notes open |
| C2 | unlocks the year | A reason of at most 500 characters and an end in the future are needed; then it can be changed, also after a restart | automated: `ClosedYearTests` from the School year page, where a blank reason and a missing end date are refused, `YearLockBarTests` from the bar on a page. The 500 characters and an end in the past have unit tests only |
| C3 | locks it again, or the time runs out | It is read-only at once; typed text stays | automated: `YearLockInputTests`; running out of time in `ClosedYearTests`, which moves the end in the database, as the shortest time is one hour |
| C4 | corrects a grade in an unlocked year | The change is stored with the reason in the audit trail | automated: `ClosedYearTests`, which reads the audit trail from the database, as the app shows none |

### Settings and maintenance

| Id | The teacher | Expected | Status |
|---|---|---|---|
| M1 | changes the theme | It applies at once and after a restart | open; following Windows is manual only |
| M2 | changes the language | It applies after a restart, with the date and number formats of that language | open |
| M3 | resets the settings | Defaults are back, the grade book is untouched | open |
| M4 | resets the database | Needs the tick; a backup is made; the app restarts empty with the first steps; theme and language stay | open |
| M5 | installs an update | See [releasing](../releasing.md) | manual only: needs an installed app |
| M6 | uses a screen reader, keyboard only or high contrast | See [accessibility](design-system.md#accessibility) | manual only |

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
screenshots and failure files as the artifacts `ui-test-results-grades`, `ui-test-results-school-years` and `ui-test-results-other` (kept for 5 days).

The release jobs **do not** need this job: UI automation depends on timing, a desktop session and the runner image,
and until it has proven stable a flaky run must not block a beta or a stable release. Revisit this after a few weeks
of runs on `dev` without a failure that had no real cause. A failing job still shows as a failed check on a pull
request.

The job runs in three parts side by side, so that each stays well under its limit of 10 minutes: `grades` runs the
tests in `Grades/`, `school-years` those in `SchoolYears/`, `other` all the rest. The filters are complementary, so no test can fall out of both. When the tests
of one part need more than 5 minutes, split that part again in the same way.

A run started by hand (**Run workflow**, or `gh workflow run ci.yml --ref <branch>`) also prints one overview image of
all screenshots into the log of each part, for readers who cannot download artifacts. Save the lines between the
`BEGIN SCREENSHOT SHEET` and `END SCREENSHOT SHEET` markers, remove the timestamps and decode them:

```sh
gh api repos/<owner>/<repo>/actions/jobs/<job-id>/logs \
  | sed -n '/-----BEGIN SCREENSHOT SHEET-----/,/-----END SCREENSHOT SHEET-----/p' \
  | grep -v 'SCREENSHOT SHEET' | cut -d' ' -f2- | tr -d '\r' | base64 -d > sheet.jpg
```

## Extending

- Write a test with `[UiFact]`, or `[UiTheory]` with `[UiVariants]` to run it in every theme and language, and put
  the steps in `AppSession.Run`. `onboarding: false` starts with the onboarding dismissed.
- Start a scenario where it begins: `AppSession.RunSeededAsync` fills the database before the app starts. `GradeBook`
  (`Seeding/`) does it through the Domain services, so the data obeys the rules. `SheetPlan` describes a whole grade
  sheet in a few lines. Take every date from the school year (`GradeBook.FirstDay`), so that a test passes on any day.
- Calculate expected averages by hand from the rules and write the calculation into the test. Never copy them from the
  app.
- Check what is stored as well as what is shown: `Read` queries the database while the app runs. Do it after the page has
  shown the result, or use `WaitForStored`. `Write` changes the database behind the app's back; use it only for what no
  user can do, such as letting an hour pass.
- `Restart` closes the window as a user does and starts the app again on the same data. Use it to show that something
  is stored and not only remembered.
- A scenario at the end of a school year sets `SheetPlan.LastDay`; `ClosedAndRolledForwardAs` starts it after the year
  was closed.
- Put what a teacher does on a page into a class in `Pages/`, such as `GradeSheetSteps`, so that a test reads like its
  scenario.
- Find elements by their literal [automation id](design-system.md#accessibility). If one is missing, add it in the
  view under those rules. Don't find elements by visible text, which is localized. The exceptions are a button of a
  `ContentDialog`, which the library gives no id (`ClickDialogButton`), a text a control template draws, such as an
  empty state (`WaitForText`), and what repeats for every record and so has no id: a list entry and its buttons
  (`ClickInEntry`) and a grid cell (`FindCell`). Those are found by their accessible name.
- Use the methods of `AppSession` (`Element`, `Navigate`, `Click`, `Type`, `Choose`, `Toggle`, `SetDate`, `SelectTab`,
  `SelectRow`, `WaitForRow`, `Screenshot`). They wait for their condition with a timeout. Add a method there for a new
  kind of control.
- Operate controls through their UI Automation patterns; `Navigate` opens a sidebar entry that way. `ClickWithMouse` is
  only for an element that offers no pattern, and for a test where the mouse matters, such as a click that takes the
  focus away from a cell being edited. A grid cell does have a `Value` pattern, but it bypasses the cell's editor. Click
  it and use the keyboard instead (`ClickCell`, `TypeKeys`, `Press`), as a teacher does.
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
