# Grades, assessments and averages

This page covers grades, assessments, how voiding works, how averages are computed and how a student's
grades are shown on the student page.

## Assessment

An `Assessment` is one graded occasion in a `GradeBucket`, such as a class test or an oral check, that many
students receive a grade for. On the grade sheet it is one column. It has a title, a date and `VoidedOn`.

Its bucket never changes after creation. Every linked grade must count toward the same bucket as its
assessment, and the closed-year interceptor resolves an assessment's year through its bucket, so moving an
assessment would move it out from under the lock of the year it came from.

An assessment is "removed" by voiding, which can be undone, like `Note.ArchivedOn` on a note. Nothing is
deleted. `AssessmentService` creates, edits, voids and restores assessments. Editing the date moves the
active grades that still carry the old date to the new one; grades whose date was edited by hand keep it.

## Grade

A `Grade` is one numeric grade in a bucket for a student. `AssessmentId` is null for a single grade with no
assessment. Otherwise the grade's bucket is always the assessment's bucket: the bucket is taken from the
assessment when the grade is recorded. The schema cannot express this, so the Domain keeps it. A partial
unique index allows at most one active grade per student and assessment.

A grade is "removed" by voiding (`VoidedOn`), which can be undone. `GradeService` records, changes, voids and
restores grades. It checks that the student was enrolled in the bucket's class on the grade's date, and that
the student is not exempt. The grade value must be on the scale; see
[Grading scale and final grade](grading-scale-and-final-grade.md).

## Voiding and what counts

A grade counts only while neither it nor its assessment is voided. Voided grades and grades of voided
assessments are excluded from averages, the class overview export and close readiness. Voiding an assessment
does not change its grades' own voided state, so restoring the assessment brings back the grades that were
not voided themselves.

## Saving a cell of the grade sheet

Each cell saves by itself when the grid commits it. The save runs **inside** the `DataGrid`'s commit, because SQLite
answers synchronously. A save must therefore never reload the sheet: replacing the rows or columns at that moment ends
the app with an `ArgumentOutOfRangeException` (issue #383). It updates its cell and the averages of its row instead.
With "Show voided grades" on, an emptied cell shows the grade just voided in place. A reload shows the newest grade of
the cell when all are voided, which is the same one unless an older voided grade was restored before.

A cell saves as soon as the user moves on, also to another cell of the same row, as in a spreadsheet. Escape takes back
only the cell that is being edited; a second Escape does not undo the cells finished before it in that row. To undo a
saved grade, void it or enter the former one again.

Date, label and comment typed in the details of a grade but not saved yet are saved when its cell is entered, also when
the grade stays the same, because moving on selects another cell. A cell that could not be saved, because its text is no
grade or the save was refused, keeps them until it is corrected. Selecting another cell without entering a grade
discards them. Voiding the grade drops them too, by emptying the cell as well as with the button in the details: the
grade is voided with its saved details. Only the button asks first, and only while voided grades are shown, because it
then reloads the sheet.

`GradeSheetGridCommitTests` commits cells through the real grid to keep this true.

## Averages

`AverageCalculator` is pure. It takes and returns `decimal`, and calculates exactly in between.

- `BucketAverage` is the plain mean of one student's grade values in a bucket.
- `SubjectAverage` is the sum of each bucket average times its weight, divided by the sum of the weights.
  Only buckets that have at least one grade take part.
- An empty bucket or subject has no average (`null`), not zero.

### Exact arithmetic

A `decimal` division such as the mean of three grades is cut after about 28 digits. A subject average built from such
means can then lie just below a rounding midpoint although the exact average is on it. With weights 5 and 95 and the
grades 0.7, 1.3, 3.3 and 1, 1.3, 5.3, the average is exactly 2.495: it is shown as 2.50 and proposes a 3, not 2.49 and
a 2.

So every mean and weighted sum is kept as an exact fraction of two `BigInteger` values (`Fraction`), which cannot
overflow. A fraction becomes a `decimal` only as a finished result, and is then cut off, not rounded, so a value below a
midpoint is never lifted onto it. Rounding happens once, for display
(see [Tokens and display](grading-scale-and-final-grade.md#tokens-and-display)).

- `AverageCalculator.SubjectAverage` takes each category's grade values, not their mean, so no caller can feed a cut
  mean back into a calculation. A calculation over several levels passes the exact value from level to level
  (`AverageCalculator.WeightedMean`) and converts only its results.
- The grade sheet, the student Grades tab and the class overview export all use this calculation.
- Averages and proposals are derived, never stored. Before issue #357, some averages exactly on a midpoint were shown
  one hundredth too low and could propose a final grade one grade too good. Those now show and propose the correct
  value, **also in closed years**. No stored row changes, and a final grade override stays as it is.

The weights are the snapshotted `GradeBucket.Weight`, never the live `BucketTemplate.Weight`; see
[Subjects, buckets and participation](subjects-buckets-and-participation.md). The grade sheet computes averages
with `GradeSheetAverages`, which delegates to `AverageCalculator`.

An archived bucket (`GradeBucket.ArchivedOn` is set) does not take part: it is excluded from averages, the grade
sheet and the student Grades tab. It can only be archived while it has no grade or assessment, so no counted grade
is hidden by it. `GradeService.RecordGradeAsync` and `AssessmentService.CreateAssessmentAsync` refuse a new record in
it with `InvariantViolationException`. See
[Editing a class's grade categories](subjects-buckets-and-participation.md#editing-a-classs-grade-categories).

## Categories with subcategories

A category with an active subcategory is a group. Its average is the weighted average of its subcategories, by the same
rule and exact arithmetic as the subject average over the top level. A category without any average takes no part, and
its weight is spread over its siblings only. The weights are relative to the siblings.

Grades and assessments are recorded only in categories without an active subcategory: `GradeService.RecordGradeAsync`,
`GradeService.RecordAssessmentGradeAsync` and `AssessmentService.CreateAssessmentAsync` refuse a group with
`InvariantViolationException`. Records that a group already holds (they can only come from a version before the
[version fence](startup-logging-and-data-paths.md#version-fence)) do not count, are shown, and can still be changed,
voided and restored.

## Student Grades tab

The Grades tab on the student page reads a student's grades for one school year through
`GradeSheetService.GetStudentGradesAsync`. It returns a `StudentGradeOverview` with one `StudentSubjectGrades`
per subject of the student's class, each with its buckets, averages and the final grade. A student who is not
enrolled in that year has no subjects.

An exempt subject lists its grades without averages and without a final grade. The tab shows the final grade
read-only, marked when it is an override. It corrects grades through `GradeService`, so the same rules apply
as on the grade sheet. A subject that was unassigned from the class is not listed at all.

## Unassigned subjects

A subject instance that was unassigned from its class (`SubjectInstance.UnassignedOn` is set) takes no new grades,
assessments or final grade overrides: `GradeService` and `AssessmentService` refuse them. It has no grades, assessments
or final grades either, because unassigning is refused while it has any. The grade sheet and the class overview export
refuse it, and the student Grades tab leaves it out. See
[Subjects, buckets and participation](subjects-buckets-and-participation.md#assigning-subjects-to-a-class).

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Data/Entities/Assessment.cs`
- `NexGrades.Data/Entities/Grade.cs`
- `NexGrades.Domain/Grades/AssessmentService.cs`
- `NexGrades.Domain/Grades/GradeService.cs`
- `NexGrades.Domain/Grades/GradeSheetService.cs`
- `NexGrades.Domain/Grading/AverageCalculator.cs`
- `NexGrades.Domain/Grading/Fraction.cs`
- `NexGrades.Domain/Grading/StudentSubjectGrades.cs`
- `NexGrades.Domain/Grading/StudentGradeOverview.cs`

## Related

- [Grading scale and final grade](grading-scale-and-final-grade.md)
- [Subjects, buckets and participation](subjects-buckets-and-participation.md)
- [Closed-year lock and audit](closed-year-lock-and-audit.md)
- [Exports](exports.md)
- [Notes](notes.md)
