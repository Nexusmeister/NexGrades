# Exports

NexGrades builds two export tables in the Domain. The App turns them into Excel files. Both are read-only, so
they also work on closed years.

## Class overview export

`SubjectOverviewExportService.BuildAsync` builds the overview of one subject instance: a row per student with
the grades and average of each bucket, the weighted subject average and the final grade.

A category with subcategories has one average column after theirs, and columns are headed by the path of the category,
such as "Oral > Poem". It has a grades column of its own only when a listed student has a grade in the group itself.

- The final grade is the effective one: the teacher's override, otherwise the proposal, and empty when neither
  exists. See [Grading scale and final grade](grading-scale-and-final-grade.md).
- The Domain sets `SubjectOverviewRow.IsFinalGradeOverridden` when the final grade is an override. The App writes `Yes` in the "Final grade set by teacher" column for those rows and leaves the cell empty otherwise.
  The column header is written by `SubjectOverviewExcelWriter` in the App.
- The column headers and the `Yes` marker are in the UI language, the language of the app. The Domain supplies the
  data only; the App reads the text from resources in the UI culture. The date in the "left on" marker of a student's
  name is formatted in the format culture. See [UI text and localization](ui-text-and-localization.md#excel-exports).
- Bucket and subject averages are numeric cells with the format `0.00`, the two decimals the app shows. The cell holds
  the unrounded value and Excel rounds it only for display. The final grade has the format `0`, and the single grades
  are text tokens such as "2-". See [Tokens and display](grading-scale-and-final-grade.md#tokens-and-display).
- Exempt students are not listed, even if they have grades.
- An unassigned subject instance has no overview: `BuildAsync` throws `InvariantViolationException`, which names the
  subject instance and says it is unassigned. The class page offers the export only for assigned subjects.
- Students who left the class appear only if they have grades in this subject or a final-grade override.
- Voided grades and grades of voided assessments are excluded. See
  [Grades, assessments and averages](grades-assessments-and-averages.md).

Averages use the snapshotted `GradeBucket.Weight`. Archived buckets are left out of the overview, so they have no
column and no weight; see
[Editing a class's grade categories](subjects-buckets-and-participation.md#editing-a-classs-grade-categories).

## Notes export

`NoteExportService.BuildAsync` collects one student's notes in a date range, oldest first. The range may span
several school years.

- The range filters on `Note.CreatedOn`. `from` is inclusive and the whole `to` day is included.
- Archived notes are left out unless `includeArchived` is set.
- The sheet name, the headers, the labels above the table and the leading word of the suggested file name are in the
  UI language (`NoteExcelWriter`, `NoteExporter.SuggestFileName`); the file name's dates are always `yyyy-MM-dd`. The
  dates in the table are Excel dates, shown in Excel's own locale, not in the format culture.
- A reversed range, a range that ends on the last supported date, or an unknown student is rejected with an
  `InvariantViolationException`.

See [Notes](notes.md).

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Domain/Export/SubjectOverviewExportService.cs`
- `NexGrades.Domain/Export/NoteExportService.cs`
- `NexGrades.App/Features/Export/SubjectOverviewExcelWriter.cs`
- `NexGrades.App/Features/Export/NoteExcelWriter.cs`

## Related

- [Grades, assessments and averages](grades-assessments-and-averages.md)
- [Grading scale and final grade](grading-scale-and-final-grade.md)
- [Notes](notes.md)
