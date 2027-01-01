# Classes, cohorts and rollover

A class exists at two levels: the cohort that lasts across years, and the class of one school year. This page
covers both, how a class is renamed, which subjects it is taught, how it moves into the next year, and the teacher
row.

## ClassGroup and ClassInstance

A `ClassGroup` is the persistent cohort. It survives renames across school years and carries no grades.
`ClassGroup.FoundedInSchoolYearId` records the year the cohort was first formed. It is a founding year, not a
scoping column, and never changes. A `ClassGroup` has a status (`Active` or `Ended`); `Ended` is set only by
an explicit teacher decision.

A `ClassInstance` is one cohort in one school year (for example "5A"). It is where teaching happens:
enrollments, subject instances and grades attach to it. `ClassInstance.SchoolYearId` is the class's year.
Its status is `Active`, `RolledForward` or `Archived`. The last two stay in the database as history.

`ClassService.CreateClassAsync` creates a new cohort and its first instance in the `Active` year, in one
transaction.

`ClassService.HasActiveClassInActiveYearAsync` reports whether the Active year has at least one `Active` class. The
students overview asks it before it adds a student (see [Students and enrollment](students-and-enrollment.md)).

## Renaming

`ClassInstance.Name` is per instance. A rename between years (5A to 6A) is a new row, never an update of a
historic one.

`ClassService.RenameClassAsync` renames an `Active` instance in place. A rolled-forward or archived instance
keeps its historic name, so renaming it is refused with `ClassNotRenamableException`. That exception is a subtype of
`InvariantViolationException` that carries the status, so the UI can word the two cases differently.
`ClassService.GetRenameStateAsync` returns a `ClassRenameState`: the status and, for a rolled-forward instance, the
name of its successor, which is the same cohort's instance in the earliest later school year. The class page reads it
to explain why the name is read-only. The cohort label of the `ClassGroup` is not changed.

An `Active` instance of a Closed year is still renamable by `ClassService`, so the closed-year lock decides. The
class page shows the shared year lock bar and enables Save only while the name is editable and the class's year (when
editing) or the Active year (when adding) is writable. Its validity check is separate: Save also needs a valid name. A
change of writability never clears the typed name. If a save still reaches `ClosedYearAuditInterceptor` and throws
`ClosedYearException`, the page shows a message and refreshes the lock. An unlocked year accepts the rename and writes
audit entries. See [Closed-year lock and audit](closed-year-lock-and-audit.md).

A new or changed name is at most 20 characters (`ClassService.MaxNameLength`). This is not a schema limit. A
longer name that already exists, for example one rolled forward unchanged, stays valid and can be saved unchanged.

## Grade level

The grade level (German "Klassenstufe", 1 to 13) of a class decides which
[layout of a subject](subjects-buckets-and-participation.md#layouts-for-grade-levels) it gets. `GradeLevels.Resolve`
returns `ClassInstance.GradeLevelOverride` when it is set, otherwise the level that the name says, otherwise nothing. A
class without a known level gets the default layout.

`GradeLevels.FromClassName` reads a name only when it cannot mean anything else: after trimming, it starts with one or
two digits, the number is from 1 to 13, and no other digit follows anywhere.

| Name | Level | Why |
|---|---|---|
| `5A`, `10b`, `10 b`, `3. Klasse` | 5, 10, 10, 3 | unambiguous |
| `1/2`, `1-2`, `1a/2a` | unknown | a mixed-age class |
| `5.2`, `5/2` | unknown | may be the second class of year 5, or a mixed one |
| `Igel`, `Q1`, `E2` | unknown | no leading number |
| `2026 AG`, `14a` | unknown | not a grade level |

The level read from a name is never stored. `ClassService.SetGradeLevelAsync` stores the one a teacher chooses, and
`null` goes back to the name. It is allowed for an `Active` instance only, and the closed-year lock and the audit apply
as for a rename.

The class page offers it for an existing class as "Grade level" (German "Klassenstufe"): "Automatic (5)" or
"Automatic (none)", after the typed name, and 1 to 13. It is saved with the name by the same Save button, so the year lock
applies to both. A rolled-forward or archived class shows it read-only. A new class gets the field once it exists.

The level is looked at only when the class gets a subject, by assignment or by rollover. Changing the level or the name
changes no subject the class already has.

## Rollover

`RolloverService.RollClassInstanceForwardAsync` rolls an `Active` class into a `Planned` year that starts
after the class's own year, in one transaction:

- The old instance becomes `RolledForward`. Nothing else about it changes.
- A new instance of the same cohort and teacher is created in the target year, with the new name. The new name is at most 20 characters, unless it is the old name unchanged.
- Active enrollments are carried over, through the same one-enrollment-per-year check that
  `EnrollmentService` uses. See [Students and enrollment](students-and-enrollment.md).
- `gradeLevelOverride` is stored on the new class as its [grade level](#grade-level). Without it the new name decides.
- Each assigned subject instance is copied. Its buckets are copied from the subject's current active `BucketTemplate`
  rows for the grade level of the **new** class, with their subcategories, not from the old snapshot. Archived templates are skipped. Participation overrides are copied
  for the students who carried over. A subject that was unassigned from the class is not carried forward. See
  [Subjects, buckets and participation](subjects-buckets-and-participation.md).

A carried subject that needs its default layout and has no active template in it first gets the default one, named by `defaultTemplateName` (the App
passes the UI-language "Grades" or "Noten"), as on assignment. The template is added in the rollover's transaction,
before the buckets are copied. `BucketTemplate` is not year-scoped, so it writes no `AuditEntry`, even when the old
year is closed, and the old year's `GradeBucket` snapshots are not changed. The name is checked before anything is
written, so an empty or too-long name is refused even when no carried subject needs the template.

A cohort can have only one class in the target year.

`RolloverService.ArchiveClassInstanceAsync` is the other disposition. It marks the instance `Archived` and
unassigns its teacher. It creates no new row and does not touch enrollments, students, grades or notes. The
caller decides whether the `ClassGroup` also becomes `Ended`.

`RolloverService.GetClassRolloverStatesAsync` reports, for every class of a year, whether it still needs a
decision, how many students carry over, a suggested next name and its successor in the target year. For a class with a
stored grade level it also suggests the next one (`SuggestedGradeLevelOverride`, at most 13). The School year page shows
the [level of each new class](school-year-lifecycle.md#grade-level-of-the-new-classes), prefilled with that suggestion.
A partly
finished rollover resumes from database state alone, because the guided end-of-year flow derives its resume
point from this.

The rollover creates the subject instances of the new class (through `CopySubjectInstancesAsync`). The other code that
creates a `SubjectInstance` is the subject assignment on the class page (see
[Subjects, buckets and participation](subjects-buckets-and-participation.md#assigning-subjects-to-a-class)).

## Class page and subjects

The class page (`ClassViewModel`) edits the name and the [grade level](#grade-level) of a class, and its subjects. The subjects section is shown for an
existing class only.

- For a rolled-forward or archived class the name is shown read-only, with a hint, and Save is disabled. The hint names
  the successor of a rolled-forward class when `GetRenameStateAsync` finds one, and says so without a name otherwise. A
  save that `ClassService` still refuses with `ClassNotRenamableException` (the class changed after the page loaded)
  shows a message, reads the status again and keeps the typed name.
- "Assign subjects…" (German "Fächer zuordnen ...") opens a checklist of the catalogue subjects that are not yet
  assigned to the class. It is `SelectItemsDialog`, the reusable checklist in `Core/SelectItems`, which takes its
  texts from the caller. Confirming needs at least one checked subject, and then all checked subjects are assigned in
  one step. When no subject is left to assign, the page says so instead of opening the dialog. The page passes no
  disabled entries (`SelectableItemOption.IsDisabled`). See
  [the checklist dialog](subjects-buckets-and-participation.md#the-checklist-dialog).
- Each assigned subject has an "Unassign" action (German "Zuordnung aufheben"). It asks nothing and hides the subject
  from the class at once. Assigning it again brings it back as it was. The action is hidden for a subject that has
  grades, assessments or final grades, because the Domain refuses to unassign it.
- The actions are shown only for an Active class of the Active year (`ShowSubjectActions`). Otherwise a hint says why
  the subjects cannot be changed (`ShowSubjectsReadOnlyHint`), and the list stays read-only. Neither the actions nor
  the hint appear until the subjects have loaded (`ClassViewModel.SubjectsLoaded`), so the hint does not flash while
  loading.
- A subject gets the layout of the **stored** level and keeps it. So while the typed name or the chosen level gives
  another level than the stored ones, and a subject that can be assigned has level layouts, Assign is disabled and a hint
  says to save first.
- The actions are enabled only while the class's school year is writable, bound to `YearLock.IsWritable`. A change of
  writability re-checks them and does not clear the typed name.
- After an assign or an unassign, the page reads the subjects again. A write refused because the year is closed
  refreshes the year lock.

Rules: [assigning subjects to a class](subjects-buckets-and-participation.md#assigning-subjects-to-a-class).

## Classes overview

The Classes overview lists the classes of one school year, chosen in a year selector. The selector offers every
school year (Planned, Active and Closed), newest start date first, read through `SchoolYearService.GetYearsAsync`. It
starts on the Active year, or on the newest year when none is Active. The choice is not persisted, so every app start
begins at the Active year again. It is kept across reloads and toggle flips. When the chosen year is missing at a reload,
the selector falls back to the Active year, or to the newest year when none is Active. Years with the same start
date are ordered by higher Id first, so the order is deterministic. The selector exists because a class would
otherwise drop out of the overview once its year is closed.

Within the selected year, the list shows only the `Active` instances. The toggle "Show rolled-forward and archived
classes" adds the `RolledForward` and `Archived` instances of that same year. Each of them shows a status badge,
"Rolled forward" or "Archived", in the Status column; an `Active` row has none. The toggle is not persisted and
resets when the app starts.

Every listed row stays openable, including those of a Closed year. The class page of a closed year shows the lock
bar and keeps Save disabled until the year is unlocked. Opening grades, exporting the subject overview and cancelling
stay available there. Renaming a rolled-forward or archived instance is refused by `ClassService` as before (see
[Renaming](#renaming)).

The Add button always creates the class in the Active year (`ClassService.CreateClassAsync`), whichever year is
selected. A new cohort starts in the year being taught now; the selector does not offer a way to create one in
another year.

The year choice and the toggle are display state in `ClassesOverviewViewModel`, not Domain rules. Year changes and
toggle flips share one guarded load, and the newest request wins: when the selection or the toggle changes quickly,
the last choice is shown. A failed read is logged and leaves the list as it was.

German (keys `Classes_Overview_ShowInactive`, `Classes_Status_RolledForward` and `Classes_Status_Archived` in
`ClassesStrings.de.resx`): the toggle reads "Archivierte und übernommene Klassen anzeigen", the badges read
"übernommen" and "archiviert". The year selector is labelled "Schuljahr" (`Classes_Overview_SchoolYear`), and its
entries end in "(geplant)", "(aktiv)" or "(abgeschlossen)" (`Classes_Overview_Year_Planned`,
`Classes_Overview_Year_Active` and `Classes_Overview_Year_Closed`).

## Teacher

A `Teacher` is in practice one row: the app owner (`IsCurrentUser`). It is an entity so that a future
handover is a data change, not a schema migration. `ClassInstance.TeacherId` and `SubjectInstance.TeacherId`
are optional.

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Data/Entities/ClassGroup.cs`
- `NexGrades.Data/Entities/ClassInstance.cs`
- `NexGrades.Data/Entities/Teacher.cs`
- `NexGrades.Domain/Classes/ClassService.cs` (`RenameClassAsync`, `GetRenameStateAsync`, `SetGradeLevelAsync`)
- `NexGrades.Domain/Classes/GradeLevels.cs`
- `NexGrades.Domain/Classes/ClassNotRenamableException.cs`
- `NexGrades.Domain/Classes/ClassRenameState.cs`
- `NexGrades.Domain/Classes/RolloverService.cs`
- `NexGrades.Domain/Classes/ClassRolloverState.cs`
- `NexGrades.Domain/Subjects/SubjectAssignmentService.cs`
- `NexGrades.Domain/SchoolYears/SchoolYearService.cs`
- `NexGrades.App/Features/Classes/ClassViewModel.cs`
- `NexGrades.App/Core/SelectItems/SelectItemsDialogViewModel.cs`

## Related

- [School year lifecycle](school-year-lifecycle.md)
- [Students and enrollment](students-and-enrollment.md)
- [Subjects, buckets and participation](subjects-buckets-and-participation.md)
- [Closed-year lock and audit](closed-year-lock-and-audit.md)
