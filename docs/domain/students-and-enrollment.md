# Students and enrollment

A student is a person; an enrollment places that person in one class for part of a school year.

## Student

A `Student` is a person. It is not year-scoped: the same row persists for the student's whole school career.
A student has a status (`Active` or `Left`). Students are changed to `Left`, never deleted.

`StudentService` creates a student and enrolls them in a class in one atomic operation, and renames students.

The students overview checks before it opens the add form. `ClassService.HasActiveClassInActiveYearAsync`
is true only when the Active school year has at least one `Active` class instance. `StudentService` accepts a
new student only into such a class, so a Planned, closed-year, archived or rolled-forward class does not count.
Without one, the overview offers to create a class and does not open the form. The form keeps its own check for
a class archived while the page is open.

## Enrollment

An `Enrollment` is the membership of a student in a `ClassInstance`. `JoinedOn` is the first day; the
enrollment is active from that date on, inclusive. `LeftOn` is the day the student left; the enrollment is no
longer active from that date on, and it is null while the student is still enrolled. A student who left keeps
the enrollment row.

A student has at most one enrollment per school year. The rule spans every class instance of that year. The
database cannot express it as a unique constraint without a denormalized `SchoolYearId` column on
`Enrollment`, and the model deliberately has none (see
[Closed-year lock and audit](closed-year-lock-and-audit.md)). The schema only prevents an exact duplicate
(student, class instance) pair with a unique index. `EnrollmentInvariants` enforces the per-year rule in the
Domain, inside a transaction that resolves the class instance to its school year and checks every enrollment
of the student in that year. `EnrollmentService`, `StudentService` and the rollover all go through it.

The check counts every enrollment row of that year, including one that has ended (`LeftOn` is set). A student
who left a class cannot be enrolled in another class of the same school year. They can be enrolled again in the
next school year. Changing classes mid-year is not supported at the moment; it is a possible future enhancement.

## Changing the joined date

`EnrollmentService.UpdateJoinedOnAsync` sets `JoinedOn` of the enrollment that links a student to a class instance.
The date is taken without its time of day, so `JoinedOn` is stored date-only. It must lie within the class's school
year, inclusive. For a student who has left, it must also be before `LeftOn`: the enrollment is no longer active from
that day on, so an equal date would leave it with no active day. Grades and assessments are not checked against the
new date.

The write goes through the closed-year lock like any other. A closed year that is not unlocked throws
`ClosedYearException`. In an unlocked closed year, the interceptor writes an `AuditEntry` that carries the year's
unlock reason. The student and the class do not change, so the one-enrollment-per-year rule is not affected.

On an existing class, the roster on `ClassPage` has an edit button on each row, for active and left students. The
button opens a panel with a date picker. The picker is limited to the school year and, for a left student, to the day
before `LeftOn`, but the Domain check is the authority. Save calls `UpdateJoinedOnAsync`, reports the outcome and
reads the roster again. A rejected date, or a closed year, keeps the panel open with the typed date. The edit buttons
are enabled only while the year is writable. Leaving the page, or its Cancel button, asks first when the date differs
from the stored one, as it does for the class name.

## Rules

See [Rules by area](../../AGENTS.md#rules-by-area) in `AGENTS.md`.

## Code

- `NexGrades.Data/Entities/Student.cs`
- `NexGrades.Data/Entities/Enrollment.cs`
- `NexGrades.Domain/Students/StudentService.cs`
- `NexGrades.Domain/Classes/ClassService.cs` (`HasActiveClassInActiveYearAsync`)
- `NexGrades.Domain/Students/EnrollmentService.cs`
- `NexGrades.Domain/Students/EnrollmentInvariants.cs`
- `NexGrades.Domain/Students/EnrollmentActivity.cs`
- `NexGrades.Domain/Common/SchoolYearDateRule.cs` (the school-year date check of `UpdateJoinedOnAsync`)
- `NexGrades.App/Features/Classes/ClassViewModel.cs` and `ClassPage.xaml` (the joined date edit)

## Related

- [Classes, cohorts and rollover](classes-cohorts-and-rollover.md)
- [Subjects, buckets and participation](subjects-buckets-and-participation.md)
- [Notes](notes.md)
