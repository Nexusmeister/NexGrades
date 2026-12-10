# Test audit (issue #274)

A review of the xUnit suites in `NexGrades.Tests` and `NexGrades.App.Tests`: which tests were redundant, weak or
missing, what changed, and what is still open. No production code changed. The counts and coverage below come from
`dotnet test` runs made while the audit was done; they were not re-run for this page.

## Summary and results

- Tests: `NexGrades.Tests` 1015 to 1045; `NexGrades.App.Tests` 1262 to 1263.
- Line coverage (Cobertura, coverlet collector, `dotnet test --collect "XPlat Code Coverage"`):
  `NexGrades.Tests` 97.79% to 98.06%; `NexGrades.App.Tests` 78.5% (no baseline was measured).
- Wall time of `NexGrades.Tests`: about 1.14 min before, about 16 to 20 s after. The gain comes from
  `SqliteTestDatabase`, which now migrates one template database per test process and copies it for each test.

## Changes in this PR

- **Deleted (redundant):** 3 round-trip tests in `AssessmentDataTests`; 2 `ProposedFinalGrade_*` tests in
  `GradeSheetAveragesTests`, merged into their twins; `GetGradeSheetAsync_NormalisesWeights_ThatDoNotSumToHundred`
  in `GradeSheetServiceTests`.
- **Merged `[Fact]` into `[Theory]`:** `EnsureActiveYearAsync` clock-date cases; start-not-before-end cases;
  year-end reminder cases; join and leave day cases for grades and assessments; backup `HasVersion` cases;
  `IsWritable` for open years; closed-year `SaveChanges` sync and async pairs; too-long name and short code;
  `GradeAverageFormatter`.
- **Fixed (weak or wrong):**
  - The zero-padding case used 2030 and never padded. It now uses 2008 and 2009.
  - The `CreateNextYearAsync` overlap test hit the wrong branch.
  - Non-deterministic `DateTime.Now` clocks were replaced with `FixedClock`.
  - Enrollment tests now assert through a fresh context.
- **Added:**
  - Rollover copies participation overrides for carried students only.
  - `ArchiveClassInstance` paths.
  - Delete rejected in open and unlocked-closed years.
  - `SubjectParticipation` closed-year lock and audit.
  - `SchoolYearResolver` for every year-scoped entity.
  - Model invariants: school-year foreign keys, no `double` or `float`, no bucket-template foreign key, no
    `ClassGroup` foreign key from grade data, known entity set.
  - Layering: Data and Domain assembly references.
  - Enrollment in another year is allowed.
  - No `FinalGrade` row is written when a proposal is returned.
  - Notes export filters on `CreatedOn`.
  - The shipped `appsettings` has an empty update `SourceOverride`.

## Invariant coverage

Each row lists the tests that pin the allowed case and the rejected case. Names are `ClassName.TestName`, without
namespace. A `*` marks a shortened tail of a test name. "Gap" marks a rule with no test on one side.

| Rule (AGENTS.md) | Allowed | Rejected |
|---|---|---|
| Nothing is deleted | `NoteServiceTests.ArchiveNoteAsync_DoesNotDeleteTheRow`; `FinalGradeOverrideTests.ClearFinalGradeOverrideAsync_SetsOverrideToNull_AndKeepsRow` | `ClosedYearAuditInterceptorTests.Delete_IsAlwaysRejected_EvenForAnEntityNotReachableFromAnySchoolYear`; `ClosedYearAuditInterceptorTests.Delete_IsRejected_ForAGradeInAnOpenOrUnlockedClosedYear`; `FinalGradeOverrideTests.SaveChangesAsync_Throws_WhenRemovingAFinalGrade` |
| School year derived by traversal | `SchoolYearResolverTests` (every year-scoped entity); per-entity closed-year tests | `ModelInvariantTests` school-year foreign key tests |
| Closed years locked and audited | `ClosedYearAuditInterceptorTests.Write_ToUnlockedClosedYear_Succeeds_AndProducesAnAuditEntry`; per-entity audit tests; `SubjectParticipation` lock test | `ClosedYearAuditInterceptorTests.Write_ToLockedClosedYear_Throws_AndPersistsNothing`; `ClosedYearAuditInterceptorTests.Write_AfterRelockAsync_Throws*`; `ClosedYearAuditInterceptorTests.Write_ToUnlockedClosedYear_Throws_OnceUnlockWindowHasExpired` |
| Averages use snapshotted bucket weight | `GradeSheetServiceTests.GetGradeSheetAsync_UsesTheSnapshottedBucketWeights_AfterATemplateWeightEdit`; `GradeSheetStudentGradesTests` (equivalent); `SubjectOverviewExportServiceTests.BuildAsync_WeightsSubjectAverageBySnapshottedBucketWeight` | `SubjectServiceTests.UpdateSubjectAsync_LeavesExistingGradeBucketsUnchanged_WhenTemplatesChange`; `RolloverServiceTests.RollClassInstanceForwardAsync_CopiesBucketsFromCurrentTemplate_NotFromOldSnapshot` |
| Business rules live in Domain | `LayeringTests` (project references) | None listed |
| No pupil data in logs or telemetry | `TelemetryTests.*EmitsNo*`; `SchoolYearServiceLoggingTests`; `DatabaseBackupServiceTests.CreateBackupAsync_LogsNoPathOrVersion`; `ExceptionRedactionTests`; `FileLoggingTests` redaction tests | The same tests assert that no pupil data is emitted, so none is listed separately |
| One school year is Active | `SchoolYearServiceTests.EnsureActiveYearAsync_ChangesNothing_WhenActiveYearAlreadyExists` | `ClassServiceTests.CreateClassAsync_Throws_WhenMoreThanOneActiveYear` |
| `CreateNextYearAsync` | `SchoolYearServiceTests.CreatesPlannedYear*` | `SchoolYearServiceTests.Throws_WhenPlannedSuccessorAlreadyExists`; `Throws_WhenPreviousYearIsNotActive`; overlap test |
| `CloseAndActivateNextYearAsync` | `YearCloseServiceTests.ClosesOldYearAndActivatesNext*` | `YearCloseServiceTests.Throws_AndChangesNothing_*` |
| Close readiness is structured | `YearCloseServiceTests.GetCloseReadinessAsync_*` | `YearCloseServiceTests.GetCloseReadinessAsync_Throws_ForMissingYear` |
| `UnlockService` | `UnlockServiceTests.UnlockAsync_SetsUnlockedUntil_ForFutureExpiry`; `UnlockServiceTests.RelockAsync_ClearsUnlockedUntilAndReason` | `UnlockServiceTests.UnlockAsync_Throws_ForBlankReason`, `*_WhenExpiryIsExactlyNow`, `*_WhenExpiryIsInThePast`, `*_ForYearThatIsNotClosed`, `*_ForReasonLongerThanMaxLength` |
| Rename in place | `ClassServiceTests.RenameClassAsync_UpdatesInstanceName_AndLeavesCohortLabel` | `ClassServiceTests.RenameClassAsync_Throws_ForNonActiveInstance` |
| Class name at most 20 characters, legacy names | `ClassServiceTests.CreateClassAsync_CreatesClass_ForNameOfExactlyMaxLength`; `ClassServiceTests.RenameClassAsync_IsNoOp_ForUnchangedLegacyNameLongerThanMax` | `ClassServiceTests.CreateClassAsync_Throws_ForNameOneOverMaxLength`; `ClassServiceTests.RenameClassAsync_Throws_WhenLegacyLongNameChangesToAnotherLongName` |
| Rollover | `RolloverServiceTests.MarksOldInstanceRolledForward_AndCreatesNewOne`; `RolloverServiceTests.EndOfYearFlow_CanResumeAndComplete_AfterOneClassFailedOnConflict` | `RolloverServiceTests.*Throws_WhenInstanceIsNotActive`; `RolloverServiceTests.RollClassInstanceForwardAsync_RollsBackEverything_WhenStudentIsAlreadyEnrolledInTargetYear` |
| Archive class instance | `RolloverServiceTests.ArchiveClassInstanceAsync_*` | `RolloverServiceTests.ArchiveClassInstanceAsync_*` (non-active and unknown instances) |
| One enrollment per student and year | `EnrollmentServiceTests.CreateEnrollmentAsync_Succeeds_ForFirstEnrollment*`; `EnrollmentServiceTests.CreateEnrollmentAsync_Succeeds_ForStudentEnrolledInAnotherSchoolYear` | `EnrollmentServiceTests.CreateEnrollmentAsync_Throws_WhenStudentAlreadyEnrolledElsewhereInSameSchoolYear` |
| Buckets are a snapshot | `SubjectAssignmentServiceTests.AssignSubjectsAsync_CopiesActiveTemplatesInSortOrder_AsBuckets` | `ModelInvariantTests.GradeBucket_HasNoForeignKey_ToBucketTemplate` |
| Participation rows only for deviations | `RolloverServiceTests.CopiesParticipationOverrides_ForCarriedStudentsOnly`; participation tests in `SubjectOverviewExportServiceTests` | None listed |
| Voiding and restoring | `GradeServiceTests.VoidGradeAsync_*`; `GradeServiceTests.RestoreGradeAsync_*`; `AssessmentServiceTests.VoidAssessmentAsync_*` | `*_Throws_WhenCalledTwice`; `GradeServiceTests.RestoreGradeAsync_Throws_ForGradeThatIsNotVoided` |
| Voided grades excluded | `VoidedGradeExclusionTests`; voided tests in `GradeSheetServiceTests` | Same tests |
| Student page and exempt subjects | `GradeSheetStudentGradesTests` | `GradeSheetStudentGradesTests` (exempt subject lists grades without averages) |
| Decimal, not float | `AverageCalculatorTests.SubjectAverage_StaysExact_NotFloatingPointDrift`; `ModelInvariantTests.Model_HasNoDoubleOrFloatProperties` | Same tests |
| Null average, not zero | `AverageCalculatorTests.BucketAverage_ReturnsNull_ForNoGrades`; `SubjectOverviewExportServiceTests.BuildAsync_ReturnsEmptyCellsNotZero_ForSubjectWithoutGrades` | Same tests |
| Illegal grade value | None listed | `GradingScaleTests.Validate_Throws_ForIllegalValue`; `GradeServiceTests.RecordGradeAsync_Throws_ForIllegalGradeValue` |
| Proposed final grade derived, never stored | `GradeSheetServiceTests.GetGradeSheetAsync_ReturnsProposalAsFinalGrade_WithoutOverride` | `GradeSheetServiceTests.GetGradeSheetAsync_StoresNoFinalGradeRow_WhenReturningAProposal` |
| Final grade override | `FinalGradeOverrideTests.SetFinalGradeOverrideAsync_StoresOverride*`; `FinalGradeOverrideTests.ClearFinalGradeOverrideAsync_SetsOverrideToNull_AndKeepsRow` | Duplicate row raises `DbUpdateException`; `FinalGradeOverrideTests.*Throws_ForIllegalFinalGrade`; `FinalGradeOverrideTests.*Throws_ForExemptStudent` |
| Notes need an enrollment; archive and restore | `NoteServiceTests.AddNoteAsync_Succeeds_ForEnrolledStudent`; archive and restore tests | `NoteServiceTests.AddNoteAsync_Throws_WhenStudentHasNoEnrollmentInSchoolYear`; `ClosedYearException` tests |
| Class overview export | `SubjectOverviewExportServiceTests.BuildAsync_IncludesStudent_WithParticipatingOverride` | `SubjectOverviewExportServiceTests.BuildAsync_ExcludesExemptStudent` |
| Notes export range and archive filter | `NoteExportServiceTests.BuildAsync_ReturnsNotesInRange_IncludingBoundaryDays`; `NoteExportServiceTests.BuildAsync_FiltersOnCreatedOn_NotLastEditedOn` | `NoteExportServiceTests.BuildAsync_ExcludesNotesOutsideRange`; `NoteExportServiceTests.BuildAsync_ExcludesArchivedNotes_ByDefault` |
| Startup, logging and data paths | `DatabaseMigrationServiceHookTests`; `StartupDatabaseMigratorTests`; `AppDataStorageTests`; `FileLoggingTests` | `StartupFailureHandlerTests`. Gaps: startup order and `Program.Main` (F3); log and settings paths under a `sqlite` override |
| Settings, backups and updates | `JsonUserSettingsStoreTests`; `AppThemeServiceTests`; `UpdateCoordinatorTests`; `ShippedSettingsTests`; `PackIdTests` | `DatabaseBackupServiceTests`. Gap: a failing `PRAGMA quick_check` (F2) |

## Slow tests

- **`NexGrades.Tests`:** every test runs in under about 2 s. The slowest is
  `AssessmentClosedYearTests.RecordAssessmentGradeAsync_WritesAGradeAuditEntry_InAnUnlockedYear`.
- **`NexGrades.App.Tests`:** the outliers are the three `StartupDatabaseMigratorTests` that wait on a file lock,
  at 5 to 6 s each. The WPF view-model tests take 1 to 2 s, mostly first-run costs under the coverage collector.

Durations are coarse: the collector reports whole seconds above 1 s, and the coverage run inflates them.

## Reviewed and kept

- Null-guard and `NotSupported` tests. They are low value but fast, so they stay.
- The three `PageNavigator*Tests` files overlap in part. They are kept for now (see F4).
- The `UiCultureResolver` `[Fact]` tests were left unmerged into theories.

## Follow-ups

Filed as issues; numbers: see PR body.

- **F1:** `AverageService` has no production caller, only its DI registration. Either remove it and move its tests
  onto `GradeSheetService`, or wire it in.
- **F2:** the failed `PRAGMA quick_check` branch of `DatabaseBackupService` cannot be tested without a seam.
- **F3:** the startup order in `App.xaml.cs` (migrator before `EnsureActiveYearAsync`) and `Program.Main` running
  Velopack first are untested. Testing them needs the startup sequence extracted.
- **F4:** organisation. Move the `RecordGradeAsync_*` tests from `GradeServiceAssessmentTests` to `GradeServiceTests`.
  Consider merging the three `PageNavigator*Tests` files.
- **Docs:** `AGENTS.md` says only SchoolYear, ClassInstance and Note carry a school-year foreign key, but
  `ClassGroup.FoundedInSchoolYearId` exists. The model test records it as a known exception. The wording should be
  updated.
- **Gap:** a student who left a class mid-year is not pinned as refused when enrolling in another class of the same
  year. The current code refuses it, because `EnrollmentInvariants` counts left enrollments.
- **Gap:** no test pins that the `sqlite` override does not move the log directory or `settings.json`. Testing it
  needs `IAppDataPaths` wired without touching the startup files.

## Code and docs disagreements found

- `AGENTS.md` (school-year foreign keys): `ClassGroup` carries `FoundedInSchoolYearId` and
  `FoundedInSchoolYear` (`NexGrades.Data/Entities/ClassGroup.cs`), so the list of entities with a school-year
  foreign key is incomplete. Tracked under Docs above.
