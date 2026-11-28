# Subjects, buckets and participation

This page covers the subject catalogue, the bucket layout of a subject, how a subject is taught to a class in
one year, and which students take part.

## Subject and BucketTemplate

A `Subject` is a catalogue entry (for example "Mathematik") with a name and a short code. It is not
year-scoped. `SubjectService.CreateSubjectAsync` adds subjects to the catalogue, and `SubjectService.UpdateSubjectAsync`
edits an existing one (see below). `Subject.IsActive` is stored only; no Domain or App code reads it yet.

A `Subject` owns `BucketTemplate` rows, which together are its bucket layout. Each template has a name, a weight, a
sort order and an `ArchivedOn` date that is `null` while the template is active. The active templates are copied into
`GradeBucket` snapshots whenever a subject instance is created. Editing a template afterwards affects only subject
instances created afterwards.

## Subject form

The subject form (`SubjectDetailPage` with `SubjectDetailViewModel`) serves Add and Edit. Its title is "Add subject"
or "Edit subject". The Subjects overview has an Edit subject action that opens it with the subject's id. The form
edits the name, the short code and the whole bucket layout. One save is one `SubjectService` call that takes all of
them: `CreateSubjectAsync` for a new subject, `UpdateSubjectAsync` for an existing one. Both take the whole layout in
display order, where the position in the list becomes the sort order, and archived templates are included.

The form lists the active templates first, each with a name and a weight in percent, and shows the sum of the active
weights. An active row can be moved up, moved down or archived; the last active row cannot be archived. Add appends a
new empty row to the active list. Archived templates are listed below, read-only, with a restore action that puts the
template back at the end of the active list. A row added in the same edit is removed rather than archived. A saved
row whose name is empty or longer than 50 characters cannot be archived until the name is fixed, because archived
rows are read-only and the name could no longer be corrected. Archiving a saved row whose weight text is not a
number first puts the stored (loaded) weight back, then moves the row to the archived list. The form checks the
layout while the user types and shows the first problem, and Save is refused while one exists. The Domain checks
the layout again on save.

While an existing subject is loading (`IsLoading`), and after a failed or not-found load, Save is disabled:
`SaveCommand` cannot run and `SaveAsync` returns early, so the add-state form can never create a new subject by
mistake. A failed load (any exception except cancellation) is logged at `Warning` with a fixed template and no record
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
- Every active template has a whole-percent weight from 1 to 100. An archived template keeps its weight, but the
  weight is not checked.
- The weights of the active templates add up to exactly 100.
- At least one template is active.

`BucketTemplateLayout.Validate` returns each finding as a `BucketTemplateIssue`: a kind, the row position and, for a
weight, the value. It never carries a template name. The App words the findings in the UI language
(`BucketTemplateIssueText`). When a save breaks a rule, `SubjectService` throws `InvariantViolationException` for the
first finding. The message names the subject id, the row index and the weight, never a template name.

## Archiving and restoring

Templates are never deleted. Archiving a saved template sets `ArchivedOn` to `IClock`'s now, and a template that is
already archived keeps its date when the subject is saved again. Restoring clears `ArchivedOn`. An archived template:

- is not copied into new subject instances;
- keeps its name and weight, so a restore brings it back as it was;
- does not count towards the weight total.

A stored template that is left out of the list makes the save fail, because a template leaves the layout only by
being archived. A template that does not exist yet cannot start archived.

## Default layout

A new subject starts with one active template that has the whole weight, named "Grades" (German "Noten"). The Domain
has no UI language, so the App passes the name in: `BucketTemplateLayout.CreateDefault` builds the layout, and
`SubjectService.GetSubjectForEditAsync` uses it for a subject that has no templates.

A subject without templates is not backfilled. `GetSubjectForEditAsync` shows the default row without storing it, and
the row is stored when the subject is next saved with the form. Until then the rollover copies no buckets for that
subject, because it copies only stored active templates.

## SubjectInstance

A `SubjectInstance` is a subject taught to one `ClassInstance` in one year. Each subject appears at most once
per class instance (unique index). It has an optional teacher, its `GradeBucket`s and its
`SubjectParticipation` overrides. Today the rollover is the only code that creates a subject instance; see
[Classes, cohorts and rollover](classes-cohorts-and-rollover.md).

## GradeBucket snapshots

A `GradeBucket` is a snapshot. It is copied from the subject's active `BucketTemplate`s when the `SubjectInstance`
is created, and is then independently editable (the model's intent; nothing edits a bucket yet). It
deliberately has no foreign key back to the template. That independence is the point: editing a template
later must never reach backwards into a past year and silently change a computed average. Existing buckets never
change when a template is edited, archived or restored.

The rollover is the only code that creates a subject instance and its buckets today (see
[Classes, cohorts and rollover](classes-cohorts-and-rollover.md)). It copies the stored active templates in sort order
(then id), with the same name, weight and sort order. Archived templates are skipped. A subject with no stored
templates gets no buckets.

The subject average uses the snapshotted `GradeBucket.Weight`, never the live `BucketTemplate.Weight`. See
[Grades, assessments and averages](grades-assessments-and-averages.md).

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
- `NexGrades.Domain/Services/SubjectService.cs`
- `NexGrades.Domain/Services/SubjectDetails.cs`
- `NexGrades.Domain/Services/BucketTemplateLayout.cs`
- `NexGrades.Domain/Services/BucketTemplateDraft.cs`
- `NexGrades.Domain/Services/BucketTemplateIssue.cs`
- `NexGrades.Domain/Services/BucketTemplateIssueKind.cs`
- `NexGrades.Domain/Services/RolloverService.cs`
- `NexGrades.App/Features/Subjects/SubjectsOverviewViewModel.cs`
- `NexGrades.App/Features/Subjects/SubjectDetailViewModel.cs`
- `NexGrades.App/Features/Subjects/SubjectDetailPage.xaml`
- `NexGrades.App/Features/Subjects/BucketTemplateRow.cs`
- `NexGrades.App/Features/Subjects/BucketTemplateIssueText.cs`

## Related

- [Classes, cohorts and rollover](classes-cohorts-and-rollover.md)
- [Grades, assessments and averages](grades-assessments-and-averages.md)
- [Grading scale and final grade](grading-scale-and-final-grade.md)
