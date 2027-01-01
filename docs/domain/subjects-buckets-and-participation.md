# Subjects, buckets and participation

This page covers the subject catalogue, the bucket layout of a subject, how a subject is taught to a class in
one year, and which students take part.

## Subject and BucketTemplate

A `Subject` is a catalogue entry (for example "Mathematik") with a name and a short code. It is not
year-scoped. `SubjectService.CreateSubjectAsync` adds subjects to the catalogue, and `SubjectService.UpdateSubjectAsync`
edits an existing one (see below). `Subject.IsActive` is stored only; no Domain or App code reads it yet.

A `Subject` owns `BucketTemplate` rows, which together are its bucket layout, or its layouts when it has one for a
[grade level](#layouts-for-grade-levels). Each template has a name, a weight, a
sort order and an `ArchivedOn` date that is `null` while the template is active. The active templates are copied into
`GradeBucket` snapshots whenever a subject instance is created. Editing a template afterwards affects only subject
instances created afterwards.

A template can be a subcategory of another template of the same subject (`ParentId`, `null` for a top-level one);
its weight is then relative to its siblings; see
[decision record 0005](../decisions/0005-nested-grade-categories-and-grade-levels.md). The database has no foreign
key for `ParentId`, so the Domain alone guarantees that a parent belongs to the same owner. Subcategories are created on
the subject form for classes that get the subject afterwards, and on a class's
[grade categories page](#editing-a-classs-grade-categories) for that class alone.

## Subject form

The subject form (`SubjectDetailPage` with `SubjectDetailViewModel`) serves Add and Edit. Its title is "Add subject"
or "Edit subject". The Subjects overview has an Edit subject action that opens it with the subject's id. The form
edits the name, the short code and the whole bucket layout. One save is one `SubjectService` call that takes all of
them: `CreateSubjectAsync` for a new subject, `UpdateSubjectAsync` for an existing one. Both take the whole tree of
`BucketTemplateDraft` values in display order, archived templates included. The position, read from top to bottom with
a template before its children, becomes the sort order. Templates are never audited and have no grades, so one save
stores the tree, and `UpdateSubjectAsync` moves stored templates between levels.

After a new subject is saved, the form offers to assign it to classes. See
[Assigning a subject to classes](#assigning-a-subject-to-classes).

The form edits the templates with `BucketTreeEditor`, the same rows and commands as a class's
[grade categories page](#the-page), including subcategories. It lists the active templates first, each with a name and
a weight in percent, and shows the sum of the top-level weights. The differences to a class's page:

- A template has no grades or assessments, so a category is never divided and every command depends on the tree alone.
- Template names need not be unique.
- Archiving a saved row takes a typed weight along. Only a weight text that is not a number is replaced by the stored
  (loaded) weight first.

The last top-level row cannot be archived. A row added in the same edit is removed rather than archived. A saved row
whose name is empty or longer than 50 characters cannot be archived until the name is fixed, because archived rows are
read-only and the name could no longer be corrected. The form checks the layout while the user types and shows the
first problem, and Save is refused while one exists. The Domain checks the layout again on save.

While an existing subject is loading (`IsLoading`), and after a failed or not-found load, Save is disabled:
`SaveCommand` cannot run and `SaveAsync` returns early, so the add-state form can never create a new subject by
mistake. A failed load (any exception except cancellation) is logged at `Error` with a fixed template and no record
content, and it shows a "could not be loaded" snackbar and navigates back, but only for the newest load (see
[Async loads in view models](async-loads-in-view-models.md)). A not-found id shows the not-found snackbar and stays on
the page with Save disabled. A save that the Domain rejects with `InvariantViolationException` shows a message that
names the name and short-code length limits. A database failure during a save (`DbUpdateException`, `DbException` or
`InvalidOperationException`) shows a generic "could not be saved, try again" message, and both save failures are
logged at `Warning` with fixed templates.

`UpdateSubjectAsync` changes the name and the short code of an existing subject. Both values are trimmed, must not be
empty, and must not exceed `SubjectService.MaxNameLength` (50) and `SubjectService.MaxShortCodeLength` (10). Saving
unchanged values is allowed, and names and short codes need not be unique. An unknown id and any violated rule throw
`InvariantViolationException`. A subject is not year-scoped, so no closed-year lock applies to the edit.

## Layout rules

`BucketTemplateLayout` holds the rules, and `SubjectService` enforces them on save:

- Every template, archived ones included, has a name. After trimming it is not empty and is at most 50 characters
  (`BucketTemplateLayout.MaxNameLength`).
- Every active template has a whole-percent weight from 1 to 100, relative to its siblings. An archived template keeps
  its weight, but the weight is not checked.
- In every group of siblings the weights of the active templates add up to exactly 100.
- At least one top-level template is active, except in the layout of a grade level, which is removed that way.
- An active template is at most on level 5 (`BucketTree.MaxDepth`) and not in an archived one.

The rules are in `BucketLayoutRules`, which a class's buckets share (`GradeBucketLayout`). Unlike the buckets of a
class, templates may have equal names among siblings, because existing subjects may hold duplicates. A class that gets
such a subject has buckets with equal names. They work as they are, but one has to be renamed before the class's
[grade categories](#editing-a-classs-grade-categories) can be saved.

`BucketTemplateLayout.Validate` returns each finding as a `BucketTemplateIssue`: a kind, the row position and, for a
weight, the value. It never carries a template name. The App words the findings in the UI language
(`BucketTemplateIssueText`). When a save breaks a rule, `SubjectService` throws `InvariantViolationException` for the
first finding. The message names the subject id, the grade level, the row index and the weight, never a template name.

## Layouts for grade levels

A subject can be weighted differently per grade level (German "Klassenstufe"). `BucketTemplate.GradeLevel` is `null` for
the default layout and 1 to 13 for the layout of that level. The reasons are in
[decision record 0005](../decisions/0005-nested-grade-categories-and-grade-levels.md#grade-levels).

- A level's layout is complete. It replaces the default layout for the classes of that level, and nothing is merged. So
  a change to the default layout does not reach a level that has its own.
- It is in use while it has an active template. Otherwise the default layout applies. The default layout always keeps an
  active template.
- Every layout follows the [layout rules](#layout-rules) by itself and has its own sort order. A stored template never
  changes its level.
- The level of a class is described in [Classes, cohorts and rollover](classes-cohorts-and-rollover.md#grade-level). It
  is looked at only when buckets are created, see [GradeBucket snapshots](#gradebucket-snapshots).

### Levels on the subject form

The form has a selector (`Layouts`) with "Default layout" and one entry per level layout in use. Each layout has its own
`BucketTreeEditor`, so switching keeps what was typed, and the editor, its commands and the row markup are the same for
all of them. Below the selector, a grade level without a layout can be chosen and added (`AddLayoutCommand`), and a level
layout can be removed (`RemoveLayoutCommand`).

- **Add** on a level without stored templates starts as a copy of the active categories of the default layout, as they are
  typed. On a level whose layout was removed and saved earlier, the removed layout comes back as it was last saved: the
  templates with `ArchivedWithLayout` are active again, and a notice says so. After a removal that is not saved yet, Add
  brings back the rows as they were in the form.
- **Remove** asks first when the layout was changed since it came into the form, and says that the changes are discarded
  when the subject is saved. A new layout that was removed is not stored.
- Save checks every layout that stays, not a removed one. While there are level layouts, the message names the layout.
- A removed level with stored templates is sent with all of them archived, so the Domain archives what is stored (below).
- Every change to a layout, adding or removing one included, counts as unsaved input for the leave prompt.

`SubjectService` reads and saves them:

- `SubjectDetails.Templates` is the default layout. `SubjectDetails.LevelLayouts` has one `LevelLayoutDetails` per level
  with stored templates, in ascending order, also when all of them are archived.
- `CreateSubjectAsync` and `UpdateSubjectAsync` take an optional list of `LevelLayoutDraft`. Without it the level
  layouts stay as they are. The subject form always passes it. With it, each level is listed once, and every stored
  template of every level is listed in its own level.
- A level is removed by archiving all its templates. Such a save archives **what is stored**, not what was edited: it sets
  `ArchivedOn` on the active templates of that level and ignores every other change to the level. What was typed there is
  not checked either.
- The templates that the removal archived have `BucketTemplateDetails.ArchivedWithLayout`. They are the layout as it was
  last saved, so restoring exactly these is a valid save. A template archived earlier does not have the flag. To keep
  both apart, the time of a removal is always later than that of the level's earlier archived templates, even when the
  clock was set back.

## Archiving and restoring

Templates are never deleted. Archiving a saved template sets `ArchivedOn` to `IClock`'s now, and a template that is
already archived keeps its date when the subject is saved again. Restoring clears `ArchivedOn`. Archiving a template
archives everything below it, and all templates archived by one save get the same `ArchivedOn`. On the form, restoring
a template brings back the subcategories that were archived with it (`BucketTemplateDetails.ArchivedWithParent`), not
the ones archived earlier. An archived template:

- is not copied into new subject instances;
- keeps its name and weight, so a restore brings it back as it was;
- does not count towards the weight total.

A stored template that is left out of the list makes the save fail, because a template leaves the layout only by
being archived. A template that does not exist yet cannot start archived.

## Default layout

A new subject starts with one active template that has the whole weight, named "Grades" (German "Noten"). The Domain
has no UI language, so the App passes the name in: `BucketTemplateLayout.CreateDefault` builds the layout, and
`SubjectService.GetSubjectForEditAsync` uses it for a subject that has no templates in its default layout.

A subject without templates is not backfilled. `GetSubjectForEditAsync` shows the default row without storing it, and
the row is stored when the subject is next saved with the form. Assigning the subject to a class and rolling a class
forward with the subject are the exceptions: each stores the default row first, in the same transaction as the buckets
(see [Assigning subjects to a class](#assigning-subjects-to-a-class) and
[Classes, cohorts and rollover](classes-cohorts-and-rollover.md#rollover)).

## SubjectInstance

A `SubjectInstance` is a subject taught to one `ClassInstance` in one year. Each subject appears at most once
per class instance (unique index). It has an optional teacher, its `GradeBucket`s and its
`SubjectParticipation` overrides. It is created when the subject is assigned to the class, or when the class is
rolled forward. Its `UnassignedOn` is `null` while the subject is taught to the class; see
[Assigning subjects to a class](#assigning-subjects-to-a-class).

## Assigning subjects to a class

`SubjectAssignmentService` assigns catalogue subjects to a class and unassigns them. The class page uses it, and the
Subjects pages use the one-subject-to-many-classes call. See
[Assigning a subject to classes](#assigning-a-subject-to-classes).

- `AssignSubjectsAsync` assigns several subjects to one class instance. The class page uses it.
- `AssignSubjectToClassesAsync` assigns one subject to several class instances. The Subjects pages use it.
- `UnassignSubjectAsync` unassigns one subject instance.
- `GetClassSubjectsAsync` reads the subjects of a class for the class page: the assigned ones, and the catalogue
  subjects that can still be assigned. It is read-only, so it also works in a closed year.
- `GetClassesForSubjectAsync` reads the classes a subject can be assigned to, for the Subjects pages. It returns a
  `SubjectClassChoices`: whether there is an Active school year (`HasActiveYear`), and one `ClassChoice` per Active
  class instance of the Active year, in name order. A `ClassChoice` has the class instance id, the name and
  `IsAssigned`. It is read-only. Classes of other years and classes that are not Active are never listed.

Subjects change only in an Active class instance of the Active school year. Any other class or year is refused with
`InvariantViolationException`.

When a subject has a level layout in use and the class has no known grade level, the class gets the default layout. The
two reads mark that case (`AssignableSubject.GetsDefaultForUnknownLevel` and `ClassChoice.GetsDefaultForUnknownLevel`;
not when a restored instance keeps its buckets), and the message after the assignment names the subjects or the classes.

Assigning:

- A subject appears at most once per class instance. The unique index on the class instance and the subject also
  covers unassigned rows, so assigning a subject that was unassigned restores its row and does not add a second one.
- Assigning a subject again clears `UnassignedOn` on the same row. Its buckets and participation overrides are kept.
  A restored instance that has no buckets gets a snapshot.
- A new instance gets a `GradeBucket` snapshot of the subject's active templates, as described below. The layout is
  chosen for each class separately. A subject whose default layout is needed and has no active template first gets the
  default template, with the whole weight, named in the UI language ("Grades", or
  "Noten" in German). The template is stored on the subject, so the catalogue changes too.
- `AssignSubjectsAsync` and `AssignSubjectToClassesAsync` run in one transaction: all subjects are assigned, or none.
  The checks run in phases, each in list order: first the class instances (missing, not Active, school year
  not Active), then that the subjects exist, then that no pair is already assigned. The first refusal found names
  the error.

Unassigning:

- It sets `UnassignedOn` to the time from `IClock`. Nothing is deleted, and the buckets and participation overrides
  stay.
- It is refused while the instance has a grade, an assessment (voided ones included) or a `FinalGrade` row (a cleared
  override included). `SubjectAssignmentService` defines "has grade records" in one place, so hiding an instance
  never hides a record.

An unassigned instance is hidden everywhere:

- The grade sheet (`GradeSheetService.GetGradeSheetAsync`) and the class overview export
  (`SubjectOverviewExportService.BuildAsync`) throw `InvariantViolationException`. Both load through
  `SubjectGradeData.LoadAsync`.
- The student Grades tab (`GradeSheetService.GetStudentGradesAsync`) leaves the subject out.
- The class page lists leave it out. Close readiness raises no warning for it (see
  [School year lifecycle](school-year-lifecycle.md)).
- The rollover does not carry it forward (see [Classes, cohorts and rollover](classes-cohorts-and-rollover.md)).
- `GradeService.RecordGradeAsync`, `GradeService.RecordAssessmentGradeAsync`,
  `GradeService.SetFinalGradeOverrideAsync` and `AssessmentService.CreateAssessmentAsync` refuse a new record in it.
  Every other write in `GradeService` and `AssessmentService` needs an existing grade, assessment or final grade row,
  and an unassigned instance has none, so those writes cannot reach it.
- `SchoolYearResolver` does not filter on `UnassignedOn`. The closed-year lock must still find the year of an
  unassigned instance. No EF global query filter is used; each query filters on `UnassignedOn` itself.

## Assigning a subject to classes

The Subjects pages assign one subject to several classes in one step. The Subjects overview and the subject form both
use `SubjectClassAssigner`, so the flow and its messages are the same in both places.

- **Subjects overview:** each row has an assign action, with the tooltip "Assign this subject to classes". It offers
  the subject of that row.
- **Subject form:** after a new subject is saved successfully, the form makes the same offer, before the page closes.
  An edit never makes it. The offer comes after the success message, so the subject is already saved when it appears.

The offer is skippable. Cancelling the dialog changes nothing, and the form closes as it does without the offer.

`SubjectClassAssigner` works in this order:

- It reads the classes with `GetClassesForSubjectAsync`. Without an Active school year, or when every class already
  has the subject, it shows an info message and does not open the dialog.
- Otherwise it opens the checklist "Assign to classes" with the classes of the Active year. A class the subject is
  already assigned to is shown checked, labelled "(already assigned)", and cannot be changed.
- A class where the subject was unassigned counts as not assigned. It is listed unchecked and can be ticked. Assigning
  it restores the hidden row with its buckets and participation overrides, as on the class page.
- Confirming needs at least one ticked class. The subject is then assigned to all ticked classes in one
  `AssignSubjectToClassesAsync` call, so all of them are assigned or none. A write that the closed-year lock refuses
  (`ClosedYearException`) shows the closed-year message. A year that is no longer Active is refused as an invariant
  instead, and shows the generic failure message, like any other refusal or a database failure. The generic failure is
  logged without record content; the closed-year message is not logged.

### The checklist dialog

The dialog is `SelectItemsDialog` in `NexGrades.App/Core/SelectItems`, a checklist. The caller passes a
`SelectItemsRequest`: the texts, already in the UI language, and one `SelectableItemOption` per entry. The class page
and the subject offer both use it. Confirming needs at least one enabled entry checked. The dialog returns the ids of
the checked enabled entries, in list order.

`SelectableItemOption.IsDisabled` is optional and defaults to `false`, so existing callers are unaffected. An entry
with `IsDisabled` set is shown checked, cannot be changed, never counts as a choice, and its id is never in the
result. The class page passes no disabled entries.

## GradeBucket snapshots

A `GradeBucket` is a snapshot. It is copied from the subject's active `BucketTemplate`s when the `SubjectInstance`
is created, and is then independently editable (see
[Editing a class's grade categories](#editing-a-classs-grade-categories)). It
deliberately has no foreign key back to the template. That independence is the point: editing a template
later must never reach backwards into a past year and silently change a computed average. Existing buckets never
change when a template is edited, archived or restored.

A `GradeBucket` can be a subcategory of another bucket of the same subject instance (`ParentId`). `BucketTree` builds
the tree for every read and for the snapshot. A bucket with an active subcategory is a group: it takes no new grade or
assessment (see [Grades, assessments and averages](grades-assessments-and-averages.md#categories-with-subcategories)).

The subject assignment and the rollover both create buckets through `GradeBucketSnapshot`, so they take the same
snapshot (see [Classes, cohorts and rollover](classes-cohorts-and-rollover.md)). `GradeBucketSnapshot.AddBuckets` uses
the layout of the class's grade level when it has an active template, and the default layout otherwise, also for a class
without a known level. It copies the tree of the stored active
templates from the top, with the same name, weight and sort order, and links each copy to the copy of its parent.
Archived templates are skipped. A default layout that is needed and has no active template first gets the default one,
on assignment and on rollover, so the subject gets a bucket. An unassigned subject instance is not carried
forward, so it gets no template on rollover.

Renaming a class, changing its grade level or changing a level's layout never changes buckets that exist. A subject that
was unassigned and is assigned again keeps its old buckets too.

The subject average uses the snapshotted `GradeBucket.Weight`, never the live `BucketTemplate.Weight`. See
[Grades, assessments and averages](grades-assessments-and-averages.md).

## Editing a class's grade categories

The UI calls a bucket a "grade category". Each assigned subject row on the class page has a "Grade categories" button
that opens `ClassSubjectBucketsPage` (`ClassSubjectBucketsViewModel`) for that subject instance. The page uses the
shared year lock, so it is editable in any writable year and read-only in a locked closed year.

### The page

`BucketTreeEditor` holds the rows, their order, the commands and the live check. The view model loads, saves, follows
the year lock and asks before unsaved input is dropped. A change of writability, a refused save and a finding never
change what was typed.

The active categories are one list, a category before its subcategories, each level set in by 24. While the layout has
subcategories, every row shows its number, which the messages name, and the form is wider. A flat layout has none of
that. A category with subcategories shows their total. The archived categories are listed below with their path.

| Command | What it does | Disabled |
|---|---|---|
| Add subcategory | Adds an empty subcategory at the end of the category. If the category has grades and no active subcategory, it is divided, see below. A line next to it says that the grades stay in it. | On level 5 |
| Remove level | Undoes a division: the only active subcategory takes the category's place and weight. The category is archived, or dropped when it was never saved. Only shown with one active subcategory. | The category has grades or assessments of its own, or its name could not be saved |
| Move up, move down | Changes places with the neighbour in the same group. The subcategories move along. | First or last of its group |
| Archive | Archives the category with everything below it. Rows that were never saved are dropped. | It or a subcategory has grades or assessments; it is the last top-level category; a saved name in it could not be saved again |
| Restore | Brings an archived category back to the end of its group, with the subcategories that were archived by the same save. | The category it is in is archived, or has grades and had no active subcategory when the page was opened; a restored row would be below level 5 |

The tooltip of a disabled button says so when the reason is the level, a grade or assessment, or the archived category
it is in.

### Reading and saving

`GradeBucketService` serves the page:

- `GetBucketsForEditAsync` reads a `SubjectInstanceBuckets`: the class and year labels and the top-level buckets as
  `GradeBucketDetails`, each with its `Children`. In every group of siblings the active ones come first in display
  order, then the archived ones. Each has `IsArchived`, `HasGradeRecords` and `ArchivedWithParent`, which is true when
  it and its parent were archived by the same save. It is read-only, so it works in a closed year. It returns `null`
  for an unknown id and throws `InvariantViolationException` for an unassigned instance.
- `UpdateBucketsAsync` saves the whole tree of `GradeBucketDraft` values in display order, in one transaction. The
  position, read from top to bottom with a bucket before its children, becomes the sort order. A stored bucket is
  renamed, reweighted, reordered, moved to another level, archived or restored in place, and a draft without an id is
  added. Every stored bucket is listed exactly once, at any level; one that is left out makes the save fail, because a
  bucket leaves the layout only by being archived. Nesting the drafts makes a cycle impossible.

`GradeBucketLayout` holds the rules. They are those of `BucketTemplateLayout` (a trimmed name of at most 50
characters, whole-percent weights from 1 to 100 on the active buckets, a total of exactly 100, at least one active
bucket), with these additions:

- The total of 100 applies to each group of siblings. A finding about the total of subcategories names the position of
  the bucket they are in. A bucket without an active subcategory has no total to check.
- The names of the active siblings are unique, trimmed and ignoring case (`BucketTemplateIssueKind.NameDuplicate`).
  The same name may be used in different groups, such as "Oral > Test" and "Written > Test".
- An active bucket is at most on level 5 (`BucketTree.MaxDepth`, finding `TooDeep`). An archived one may lie deeper.
- An active bucket is not in an archived one (`ActiveUnderArchived`).

An archived bucket needs a valid name too. Its weight is kept but not checked. The first finding becomes an
`InvariantViolationException` that names the subject instance and the row position, never a name.

Dividing a bucket:

- Grades and assessments are in buckets without active subcategories only. A bucket that has any, voided ones included,
  cannot get its first active subcategory.
- To divide such a bucket, a new bucket takes its place, name and weight, and the stored one becomes the first child
  with weight 100. No grade changes its bucket, and the averages stay the same until another child has a grade. This is
  one possible save of `UpdateBucketsAsync`, not an operation of its own.
- A bucket that already has an active subcategory is not checked. So a group in which a version without subcategories
  recorded a grade can still be edited.

Archiving:

- A bucket with any grade or assessment, voided ones included, cannot be archived, and neither can one with such a
  bucket below it. Archiving a bucket archives everything below it, and all rows archived by one save get the same
  `ArchivedOn`. Restoring clears `ArchivedOn`.
- A bucket whose subcategories are all archived takes grades again. Grades that it already holds itself, which only a
  version without subcategories could record in a group, count again too, so averages can change. The page says
  so next to the category before the save, and the last subcategory can still be restored there.
- Nothing is deleted. A new draft cannot start archived.
- An archived bucket is excluded from averages, the grade sheet, the student Grades tab, the class overview export and
  close readiness (`BucketWeightsNotHundred` counts active buckets only). It takes no new grade or assessment:
  `GradeService.RecordGradeAsync` and `AssessmentService.CreateAssessmentAsync` throw `InvariantViolationException`.

Edits stay on the class's own rows. They never touch the subject's `BucketTemplate`, and a rollover still snapshots
from the templates, so a class's edits are not carried forward. A write to a locked closed year throws
`ClosedYearException`; in an unlocked closed year it is audited (see
[Closed-year lock and audit](closed-year-lock-and-audit.md)). The tree is saved one level at a time from the top, so
the audit entry of a new subcategory holds the stored id of its parent and not a temporary one.

## SubjectParticipation

Default participation follows class enrollment: an enrolled student takes part. A `SubjectParticipation` is
the per-student override of that rule (an elective, a religion/ethics split, an exemption). Rows exist only
for deviations, so the common case has no rows.

`Mode` is `Participating` or `Exempt`. An exempt student cannot receive a grade or a final grade in that
subject instance. The grade sheet shows no averages for them, and the class overview export leaves them
out. `From` and `To` describe the period of the override. The rollover copies them unchanged, and no Domain
rule checks them yet.

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Data/Entities/Subject.cs`
- `NexGrades.Data/Entities/BucketTemplate.cs`
- `NexGrades.Data/EntityMapConfigs/BucketTemplateConfiguration.cs`
- `NexGrades.Data/Entities/SubjectInstance.cs`
- `NexGrades.Data/Entities/GradeBucket.cs`
- `NexGrades.Data/Entities/SubjectParticipation.cs`
- `NexGrades.Data/Entities/ParticipationMode.cs`
- `NexGrades.Domain/Subjects/SubjectService.cs`
- `NexGrades.Domain/Subjects/SubjectDetails.cs`
- `NexGrades.Domain/Subjects/LevelLayoutDetails.cs`
- `NexGrades.Domain/Subjects/LevelLayoutDraft.cs`
- `NexGrades.Domain/Classes/GradeLevels.cs`
- `NexGrades.Domain/Subjects/BucketTemplateLayout.cs`
- `NexGrades.Domain/Subjects/BucketLayoutRules.cs`
- `NexGrades.Domain/Subjects/BucketTemplateDraft.cs`
- `NexGrades.Domain/Subjects/BucketTemplateDetails.cs`
- `NexGrades.Domain/Subjects/BucketTemplateIssue.cs`
- `NexGrades.Domain/Subjects/BucketTemplateIssueKind.cs`
- `NexGrades.Data/EntityMapConfigs/SubjectInstanceConfiguration.cs`
- `NexGrades.Domain/Subjects/SubjectAssignmentService.cs`
- `NexGrades.Domain/Subjects/GradeBucketSnapshot.cs`
- `NexGrades.Domain/Subjects/GradeBucketService.cs`
- `NexGrades.Domain/Subjects/GradeBucketLayout.cs`
- `NexGrades.Domain/Subjects/GradeBucketDraft.cs`
- `NexGrades.Domain/Subjects/GradeBucketDetails.cs`
- `NexGrades.Domain/Subjects/SubjectInstanceBuckets.cs`
- `NexGrades.Domain/Subjects/ClassSubject.cs`
- `NexGrades.Domain/Subjects/ClassSubjectOverview.cs`
- `NexGrades.Domain/Subjects/AssignableSubject.cs`
- `NexGrades.Domain/Subjects/ClassChoice.cs`
- `NexGrades.Domain/Subjects/SubjectClassChoices.cs`
- `NexGrades.Domain/Classes/RolloverService.cs`
- `NexGrades.App/Features/Classes/ClassViewModel.cs`
- `NexGrades.App/Features/Classes/SubjectInstanceRow.cs`
- `NexGrades.App/Features/Classes/ClassSubjectBucketsPage.xaml`
- `NexGrades.App/Features/Classes/ClassSubjectBucketsViewModel.cs`
- `NexGrades.App/Core/SelectItems/SelectItemsDialog.xaml`
- `NexGrades.App/Core/SelectItems/SelectableItemOption.cs`
- `NexGrades.App/Features/Subjects/SubjectsOverviewViewModel.cs`
- `NexGrades.App/Features/Subjects/SubjectDetailViewModel.cs`
- `NexGrades.App/Features/Subjects/SubjectDetailPage.xaml`
- `NexGrades.App/Features/Subjects/BucketTreeEditor.cs`
- `NexGrades.App/Features/Subjects/BucketTreeTemplates.xaml`
- `NexGrades.App/Features/Subjects/BucketRowState.cs`
- `NexGrades.App/Features/Subjects/BucketTemplateRow.cs`
- `NexGrades.App/Features/Subjects/BucketTemplateIssueText.cs`
- `NexGrades.App/Features/Subjects/SubjectClassAssigner.cs`

## Related

- [Classes, cohorts and rollover](classes-cohorts-and-rollover.md)
- [Grades, assessments and averages](grades-assessments-and-averages.md)
- [Grading scale and final grade](grading-scale-and-final-grade.md)
