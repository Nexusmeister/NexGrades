# 0005: Nested grade categories and grade levels

- Status: Accepted by the project lead under delegation. **The owner's confirmation is pending.** Slice S0 is in `dev`
  (PR #356), and S1 goes there before the confirmation. S2 to S6 are built on an integration branch and wait for it
  (see [Release plan](#release-plan) and [For the owner](#for-the-owner-decisions-that-are-hard-to-reverse)).
- Built: S2 to S6 are on the integration branch `feature/346-nested-buckets`.
- Date: 2026-12-31
- Issues: #344, #345, #346; prerequisites #355 (slice S0) and #357 (rounding)

## Context

The three issues ask for this:

- **#346:** a grade category (`GradeBucket`) can contain further categories, to any depth. The owner's example:
  30 % oral, of which 20 % poem, 30 % something else and 50 % lessons, which is divided again; 70 % written, and so on.
- **#345:** the categories inside a category have weights of their own.
- **#344:** one subject can be weighted differently per grade level (German *Klassenstufe*): German in year 1 differs
  from German in year 2.

Today a subject has one flat list of `BucketTemplate` rows. It is copied into `GradeBucket` rows when a subject is
assigned to a class or a class is rolled forward. `AverageCalculator`, the grade sheet, the student Grades tab, the
export, close readiness and both editors all assume that flat list.

Three facts limit the design:

- `dev` is published as a beta at every merge, so everything that reaches it is a release. A migration that has
  reached `dev` is never removed.
- Teachers' databases hold closed years. Existing averages must not change, and rows of closed years must not be
  rewritten outside the audit.
- `README.md` tells users of the portable zip to unzip each version into a new folder, and all versions share one
  database. An older version opening a newer database is therefore a normal case, not a theoretical one.

In this record a **group** is a category with at least one active subcategory. A **leaf** is a category without one.

## Options considered

1. **Parent id on each row (adjacency list).** Chosen. One nullable column; null means top level, so every existing row
   is already correct.
2. **A stored path or nested sets.** Rejected. Moving or splitting a category would rewrite many rows, each of them an
   audit entry in an unlocked closed year. A subject has a handful of categories, which are always loaded together, so
   there is no query to speed up.
3. **The tree as JSON on `SubjectInstance`.** Rejected. Grades and assessments refer to a category by foreign key.
4. **Absolute weights** (a leaf stores its share of the whole subject). Rejected. The owner's example gives relative
   weights, and a change at the top would change every row below it.
5. **A separate layout entity for grade levels.** Rejected for now. It would need a backfill that links every existing
   template to a layout row. A nullable level on the template needs none.

## Decision

### Tree and weights

- `GradeBucket` and `BucketTemplate` get a nullable `ParentId` that refers to the same table. The schema does not limit
  the depth. The Domain does: `BucketTree.MaxDepth = 5`, where a top-level category has depth 1. Saving enforces the
  limit; reading does not.
- A weight is a whole percent from 1 to 100 **relative to its siblings**. The active members of each sibling group add
  up to 100.
- The depth limit counts **active** categories only. An archived category may lie deeper: splitting a category at depth
  4 that has archived children moves them to depth 6. Restoring one that would be active below depth 5 is refused.
- Grades and assessments are recorded in leaves only.
- The active names of a class's buckets are unique among siblings, trimmed and ignoring case. Template names need not
  be unique, as today: existing subjects may hold duplicates, and a new rule would block unrelated edits of them.
- Where a category is shown without its surroundings (column headers, pickers, export headers, readiness texts, screen
  reader names), it is named by its path, such as `Oral > Poem`. The separator is `BucketTree.PathSeparator`. The path
  of a top-level category is its name.
- `SortOrder` is the 1-based position in the whole saved list, read from top to bottom with a parent before its
  children. For a flat list that is today's value.

### Averages

- A leaf's average is the mean of its counting grades. A group's average is
  Σ(child average × weight) ÷ Σ(weight), over the active children that have an average. The subject average is the
  same formula over the top level.
- A category without any average (`null`) takes no part, and its weight is spread over its siblings only. If the poem
  grade is missing, the other oral categories share its weight; written keeps its 70 %.
- **The arithmetic is exact.** Today a `decimal` mean is cut after about 28 digits, so an average that is exactly 2.495
  can become 2.4949…, is shown as 2.49 and leads to the proposal 2 instead of 3. #357 fixes this for flat layouts
  **before S1**. S1 must keep it: the exact value passes from level to level, and only a result becomes a `decimal`.
  Rounding happens once, for display. The proposed final grade is still derived from the displayed subject average.
- With `ParentId` null everywhere, the result is that of the flat calculation after #357. Nesting changes no existing
  average.
- Grades stored directly in a group do not count, but they are shown (see
  [Older versions](#older-app-versions-and-the-version-fence)).

### Splitting a category that has grades

A category with grades or assessments cannot become a group. To divide it, a new category takes its place, name and
weight, and the old one becomes the first child with weight 100. No grade or assessment changes its bucket, and every
average stays the same until a second child has a grade.

The Domain has no split operation. `UpdateBucketsAsync` accepts any valid tree of the stored and new buckets of one
subject instance, so a split is one possible save. The editor builds it.

### Archiving

- Archiving a group archives its whole subtree. Every row gets the same `ArchivedOn`, so
  `ArchivedOn == null` stays the complete test for "in use" and no query has to look at ancestors.
- An active category never has an archived parent.
- A category can be archived only while neither it nor a descendant has a grade or an assessment, voided ones included.
- Archiving all children of a group turns it into a leaf again.
- Restoring a group in the editor also restores the descendants that were archived together with it (the same
  `ArchivedOn`), not the ones that were archived earlier.

### Foreign key without a database constraint

The relationship is configured in the EF model with `ExcludeForeignKeyFromMigrations()` (new in EF Core 11), so the
database has the column and an index but no foreign key constraint. Both variants were generated and run against
seeded databases:

| | With the constraint | Without it (chosen) |
|---|---|---|
| Steps | adds the columns, then copies `GradeBuckets` and `BucketTemplates` into new tables, drops the old ones and renames | adds two columns and two indexes |
| Transactions | several, because `PRAGMA foreign_keys` cannot change inside one | one, including the history row |
| Interrupted at the table swap | the next start fails with `duplicate column name: ParentId`; the teacher has to restore the backup by hand | rolled back; the next start repeats the migration |
| Existing rows | copied; ids, weights, grades, indexes and id counters were intact in a test | not touched |

"The next start repeats the migration" also holds when the process is killed during it. The data is rolled back, and EF
Core's migration lock row (`__EFMigrationsLock`), which stays behind, is removed by the next start once nobody else has
the database open (#376, fixed by #382; see
[startup, logging and data paths](../domain/startup-logging-and-data-paths.md)).

The constraint would protect little. Nothing is ever deleted, and it cannot express the rule that matters, which is
that a parent belongs to the same subject instance or subject. The Domain guarantees that rule, because a save is one
nested list for one owner. A constraint can be added later at the price of the rebuild.

### Closed years and the audit

- `SchoolYearResolver` keeps resolving a bucket through `SubjectInstanceId`, never through `ParentId`. It needs no
  change, and no year column is added.
- `ClosedYearAuditInterceptor` collects changed values **before** the insert. If a new parent and its child are saved in
  one `SaveChanges`, the audit entry of the child records EF's temporary id. In a test, `ParentId` was logged as
  `-2147482644`. `UpdateBucketsAsync` therefore saves **one tree level at a time, top down, in one transaction**, and
  sets `ParentId` from the stored id. The interceptor takes part in the caller's transaction.
- The migrations write no data, so no row of a closed year changes without an audit entry.

### Grade levels

- `BucketTemplate.GradeLevel` is nullable. Null is the default layout. The templates of one level form a **complete
  layout** that replaces the default one; nothing is merged. Every row of a tree carries the level, and it never changes
  after creation.
- A level's layout is in use while it has at least one active template. Otherwise the default layout applies, so a
  level layout is removed by archiving all its templates. The default layout always keeps an active template.
- Levels go from 1 to 13. A class's level is `ClassInstance.GradeLevelOverride` when set, otherwise the level read from
  its name, otherwise unknown. An unknown level uses the default layout.
- The level is evaluated only when a snapshot is taken: on a new assignment and on a rollover, where the **new** class
  counts. Existing subject instances never change. A subject that was unassigned and is assigned again keeps its old
  buckets.

**Reading the level from the name** is sound only for names that cannot mean anything else. The rule: after trimming,
the name starts with one or two ASCII digits, the number is from 1 to 13, and no other digit follows anywhere.

| Name | Level | Why |
|---|---|---|
| `5A`, `10b`, `10 b`, `3. Klasse` | 5, 10, 10, 3 | unambiguous |
| `1/2`, `1-2`, `1a/2a` | unknown | a mixed-age class; "the leading number" would silently weight it as year 1 |
| `5.2`, `5/2` | unknown | may be the second class of year 5, or a mixed one |
| `Igel`, `Q1`, `E2` | unknown | no leading number |
| `2026 AG`, `14a` | unknown | not a grade level |

The level read from a name only selects a layout that the teacher made for exactly that level, and S6 shows it on the
class page, where it can be overridden. It is never stored as if the teacher had entered it. Until S6 no level layout
can exist, so a wrong reading has no effect.

### Older app versions and the version fence

A version without knowledge of a migration ignores it: EF Core reports nothing pending and the app starts. The current
code was run against a nested database (oral 30 % with two halves graded 1, written 70 % graded 4):

- It showed the average 2.24 instead of 3.1, and so proposed the final grade 2 instead of 3, without a warning.
- It accepted a grade directly in the group.
- Close readiness reported a weight total of 200. The class editor refused to save.
- It would copy a nested template as a flat list of buckets.

Published versions cannot be repaired. Therefore:

- **S0 adds a fence before any schema change:** a version refuses to start on a database that contains a migration it
  does not know. All versions from S0 on are safe with every later schema.
- **The fence only sees migrations.** A version that knows the columns but not their meaning would pass it. So a column
  never ships before the code that reads it: S1 makes all reads tree-aware before S2 adds the column, and the level
  columns ship in S5 together with their Domain code, not in S2.
- **Data without a new column passes the fence too.** S6 adds no migration, so an S5 build opens data that S6 wrote. A
  slice therefore has to preserve what a later slice stores in its columns, even while it does not show it. For S5 this
  means that the rollover passes on a class's grade level.
- Versions older than S0 stay a known risk for people who start one by hand. The release notes of the first beta with S2
  say so. If such a version recorded a grade in a group, the grade sheet and the student page show it in a column or row
  of the group, and it does not count. The teacher voids it and enters it in a subcategory. Such a group stays editable.

## Deviations from the first proposal

| Proposal | Decision | Reason |
|---|---|---|
| Schema first (S1), then reads (S2) | reads first, then schema | a release with the column but flat reads would miscalculate nested data later, and the fence cannot detect it |
| No guard for older versions | S0, a version fence | see above |
| All four columns in one migration | two migrations; grade levels in S5 | same reason; it also keeps unconfirmed columns out of released databases. Neither migration rebuilds a table, so a second one is cheap |
| Every existing average stays identical | identical to the flat calculation after #357 | a few exact midpoints are shown too low today |
| Self-referencing foreign keys | relationship in the model, no database constraint | avoids a rebuild that is not atomic |
| Splitting as an operation | a valid tree saved by `UpdateBucketsAsync` | one rule set, one save, and undoing a split needs nothing extra |
| Tree snapshot in the template slice | in S2 | an S2 to S3 version opening a newer database would flatten nested templates |
| Leading number of the class name | only when no other digit follows | `1/2`, `5.2` |
| Names unique among active siblings | for buckets only | existing subjects may hold duplicate template names |
| Grade-level Domain before the editors | after them | nothing uses it earlier, and it builds on the nested drafts |

## Slices

### Release plan

- S0 (#355) is in `dev` since 2026-12-31 (PR #356). The rounding fix (#357) and S1 follow there, in this order. None of
  them changes the schema.
- S2 to S6 are built on the integration branch `feature/346-nested-buckets`, which starts from `dev` after S1. Each
  slice is a pull request against that branch. The branch reaches `dev` only after the owner has confirmed the points
  in [For the owner](#for-the-owner-decisions-that-are-hard-to-reverse).

What this changes for the safety of the slices:

- No beta contains S2 to S6 before the confirmation. Until then the schema, the migrations and the rules can still
  change. A migration becomes permanent when it reaches `dev`, not when its slice is merged.
- **Every slice still has to be safe as a release of its own.** The owner may confirm only a part. The branch can then
  go to `dev` up to S4 (nesting, #345 and #346) and with S5 and S6 later (grade levels, #344). The order of the slices
  and the rules about columns and the fence stay as they are.
- A build of the integration branch is used with a throwaway database only. On real data it would apply migrations that
  may still change, and the fence would then keep the released version from opening that data.
- `dev` is merged into the integration branch regularly. If `dev` has gained a migration, the migrations of the branch
  are removed and generated again after it. If a slice changes a migration that is on the branch only, it is generated
  again as well. Both give it a new id, so the fence stops outdated development databases.
- `ReleasedBetaUpgradeTests` upgrades the rows of a school that a released beta wrote through its own services and
  compares every row and every average with what that beta computed.
- CI runs `build` (with the smoke start) and `test` for a push to any branch, but the package check only for a pull
  request against `dev` or `main`. The pull request that takes the branch to `dev` therefore has to pass everything
  again, together with an upgrade of a database made by the latest beta. `BucketParentsMigrationTests` (S2) starts from
  the last migration that `dev` has at that time, and `GradeLevelsMigrationTests` (S5) from `AddBucketParents`.
- Pull requests against the integration branch say "Refs". The one that reaches `dev` closes the issues.

### Overview

One issue and one pull request each, in this order. "Proposal" gives the number in the first proposal.

| Slice | Content | Proposal | Visible to the teacher | Closes |
|---|---|---|---|---|
| S0 | Version fence (**done**, PR #356) | new | only on a newer database | |
| S1 | Tree-aware calculation and display, no schema change | S2 | nothing | |
| S2 | `ParentId` columns, wiring, leaf rule, tree snapshot | S1, part of S5 | nothing | |
| S3 | Nested editor per class | S4 | yes, complete for a class | |
| S4 | Nested subject template | S5 | yes | #345, #346 |
| S5 | Grade-level columns and choice of layout, Domain only except for the rollover call | S3 | nothing | |
| S6 | Grade-level UI | S6 | yes | #344 |

After S3 alone, a nested layout applies to that class and year only and is not rolled forward. That is today's rule for
every class edit, and the page already says so.

Rules for all slices:

- A broken rule or bad input throws `InvariantViolationException`, naming ids, positions and weights, never a category
  name. A write to a locked year throws `ClosedYearException`.
- Every slice keeps the existing tests for flat layouts unchanged, except where a slice names one. They are the proof
  that flat averages, columns, exports and messages stay identical.
- New UI text goes into the English and the German resource file. New German terms go into
  `docs/domain/german-glossary.md`: Unterkategorie (subcategory) and Klassenstufe (grade level).

### S0: Version fence

**Done:** issue #355, merged into `dev` with PR #356. The behaviour is described in
`docs/domain/startup-logging-and-data-paths.md`. This section keeps what was decided.

**Data.** New `DatabaseNewerThanAppException` in `NexGrades.Data/Services/`, sealed, with a constant message and no
values. `DatabaseMigrationService.RunAsync` reads the applied migrations first and throws it when one of them is not in
`Database.GetMigrations()`. This happens before the pre-migration step, so no backup is taken and nothing is migrated.
A database reset that was already scheduled is applied before the check.

**App.** `StartupFailureHandler.BuildMessage` gets a case with the keys `Infrastructure_Startup_DatabaseNewer` and
`Infrastructure_Startup_DatabaseNewer_WithLogFolder_Format`. The text says that the data was last used by a newer
version, that it is unchanged, and that the newest version has to be installed. `StartupDatabaseMigrator` must not wrap
the exception, and it does not store `LastRunVersion` on this path.

A developer who switches from a branch with a migration back to `dev` is stopped as well and deletes the development
database. That is accepted; there is no exception for Development.

**Tests.** `DatabaseMigrationServiceHookTests`: unknown applied migration throws, the hook does not run, the file keeps
its rows; unknown and pending together throw; an up-to-date and a new database still start.
`StartupDatabaseMigratorTests`: the exception passes through unwrapped and no backup exists.
`StartupFailureMessageTests`: both texts.

**Docs.** `startup-logging-and-data-paths.md` (startup sequence, failures), `updates-backups-and-settings.md` (updates),
`README.md` (updates: do not go back to an older version).

### S1: Tree-aware calculation and display

No schema change. The projections carry a `ParentId` that is always null for now, so behaviour is unchanged. #357 is
merged first.

**Domain, `Grading/`.**

- `BucketTree` (public static) has `MaxDepth`, `PathSeparator`, `Flatten` and
  `Build<T>(IEnumerable<T> nodes, Func<T, int> id, Func<T, int?> parentId, Func<T, int> order, Func<T, string> name)`.
  `Build` returns the top-level `BucketTreeNode<T>` list. A node has `Item`, `Parent`, `Children`, `Depth`, `Path` and
  `IsLeaf`. Siblings are ordered by sort order, then id. `Flatten` returns the nodes with a parent before its children.
- `Build` knows nothing about archiving; the caller chooses the rows. Every read (averages, grade sheet, student page,
  export, readiness, snapshot) passes **active rows only**, so there `IsLeaf` means "no active subcategory". The editors
  of S3 and S4 pass **all rows**. They use order, depth and path, but not `IsLeaf`: for them a group is a row with a
  child that is not archived. A node whose parent is not in the input counts as top level, so nothing is hidden.
- Rows that cannot be reached from a top-level row form a cycle, and `Build` throws `InvariantViolationException` with
  their ids. The services cannot create a cycle, so it means a damaged database, and no grade is better than a wrong
  one. **Effect:** the grade sheet, the export and the category editor of that subject instance fail to load. So does
  the Grades tab of every student of the class in that year. Close readiness fails, so **the year cannot be closed**.
  The app still starts, and other classes stay usable. The way out is to restore a backup.
- `AverageCalculator`: the weighted mean of #357 becomes a method for one sibling group that takes and returns the exact
  value. `SubjectAverage` and the recursion both call it. No level works with the `decimal` result of another.
- `GradeSheetAverages.Compute` keeps its signature and recurses. `BucketAverages` has an entry for every node. Only
  grades of leaves count. The export uses the same recursion instead of its own loop.
- `GradeSheetBucket` gets the trailing optional parameters `int? ParentId = null, int Depth = 1, bool IsLeaf = true` and
  an init property `Path` that defaults to `Name`. `StudentBucketGrades` gets the same. `GradeSheet.Buckets` and
  `StudentSubjectGrades.Buckets` list all nodes, a parent before its children.
- `SubjectGradeData.BucketRow` gets `int? ParentId`.

**Domain, elsewhere.**

- `SubjectOverviewExportService`: a leaf keeps its two columns. A group has one `BucketAverage` column after the columns
  of its children, as the subject average follows the categories. `BucketName` is the path. Only if a group has grades
  of its own does it also get a `BucketGrades` column, before its children.
- `YearCloseService`: `BucketWeightsNotHundred` is checked for each sibling group and can be raised several times per
  subject, in tree order. `CloseReadinessIssue` gets a trailing `string? BucketPath = null`, which is null for the top
  level. `SubjectWithoutGrades` and `StudentWithoutGrade` look at leaves only.

**App.**

- `GradeSheetColumnBuilder`: for a leaf as today. For a group: its own assessments and other grades, if any, then the
  children, then its average. `CellIndex` still follows `GradeSheet.Buckets`. `BucketName` is the path.
- `GradeSheetViewModel.Buckets` (the picker for a new assessment) holds leaves only; `GradeSheetPage.xaml` shows `Path`.
  `_sheetBuckets` keeps all nodes. `ApplySheet` preselects `NewAssessmentBucket` from the leaves, not from
  `sheet.Buckets`, whose first entry can be a group. Otherwise the rule stays: the first one, or the one chosen before.
  If that one has become a group, nothing is selected, as for an archived one today.
- `StudentBucketRow` gets `Depth`, `Path` and `IsLeaf`. The visible `Name` stays, and `StudentPage.xaml` indents by
  depth. `AutomationName` and `StudentGradesViewModel.EditorBucketName` use the path, because two groups may have
  subcategories with the same name. A group shows name, weight, average and any grades of its own, without "Add grade"
  and without the empty state. `StudentGradesViewModel.CanBeginAddGrade` needs a leaf.
- `ReadinessItemText`: with a `BucketPath` it uses the new key `SchoolYears_Readiness_GroupWeightsNotHundred_Format`.

**Tests.** `BucketTreeTests` (order, depth, path, missing parent, archived rows in the input, cycle of one, two and
three rows). `GradeSheetAveragesTests` with trees built in memory: the owner's example; an empty leaf and an empty
group renormalise among siblings only; no grade at all gives null; voided grades; grades in a group do not count; a
group with one child of weight 100 has exactly the child's average, including a non-terminating one; the example of
#357 gives 2.50 and the proposal 3, flat and inside groups on five levels; a flat layout equals `SubjectAverage`
exactly. `GradeSheetColumnBuilderTests`, `StudentGradesRowTests`, `StudentGradesViewModelTests`,
`ReadinessItemTextTests` and `GradeSheetViewModelTests` for a nested sheet: the preselected category is a leaf when
the first category is a group, and two subcategories named alike have different accessible names and editor titles.

**Docs.** None that describe a feature. The averages section of `grades-assessments-and-averages.md` is updated in S2.

### S2: Schema, leaf rule and snapshot

**Data.**

- `GradeBucket` and `BucketTemplate`: `int? ParentId`, `Parent`, `ICollection<…> Children`, with XML docs that state
  the meaning of null, the relative weight and the same-owner rule.
- Both configurations: `HasOne(e => e.Parent).WithMany(e => e.Children).HasForeignKey(e => e.ParentId)`
  `.OnDelete(DeleteBehavior.Restrict).ExcludeForeignKeyFromMigrations()`, with a comment that links this record.
- Migration `AddBucketParents`. Expected content: two `AddColumn`, two `CreateIndex`, nothing else.

**Domain.**

- The projections of S1 read the real `ParentId`: `SubjectGradeData.LoadAsync`,
  `GradeSheetService.LoadStudentClassDataAsync`, `YearCloseService`.
- `GradeService.RecordGradeAsync`, `RecordAssessmentGradeAsync` and `AssessmentService.CreateAssessmentAsync` refuse a
  bucket that has an active child. Changing, voiding and restoring existing records stays possible, as for archived
  buckets.
- `GradeBucketSnapshot.AddBuckets` copies the active template tree from the top, with name, weight and sort order. It
  links the copies through the `Parent` navigation, not through ids, and stores no reference to a template. One save is
  enough here, because a snapshot is only ever taken in a Planned or Active year, which is not audited.
- Until S3 and S4 replace the flat editors, `GradeBucketService.UpdateBucketsAsync` and
  `SubjectService.UpdateSubjectAsync` refuse an owner that has a row with a `ParentId`. Such a row can only come from a
  newer version.

**Tests.**

- `BucketParentsMigrationTests`: migrate to `20261209134011_AddGradeBucketArchivedOn`, seed an active and a closed year
  with two categories each, an archived one, assessments, voided grades, a final grade override and an audit entry, then
  migrate. Every row and value is unchanged, `ParentId` is null everywhere, no audit entry was added, and the subject
  averages, proposals and export cells equal the literal values from before. The SQL of
  `IMigrator.GenerateScript(previous, AddBucketParents)` contains no `DROP TABLE` and no `ef_temp`.
- `ModelInvariantTests.GradeBucket_HasNoForeignKey_ToBucketTemplate` is **narrowed, not dropped**: the only foreign key
  to `BucketTemplate` is its own `ParentId`. New: `ParentId` of both entities refers to its own entity.
- Against the database for a nested instance: grade sheet, student grades (also exempt), export and readiness; the leaf
  rule allowed and refused for each of the three methods; assignment and rollover copy a tree of three levels, skip an
  archived subtree, and leave the copy unchanged when the template changes later.
- A cycle written directly to the database, at service level: `GradeSheetService` (sheet and student grades), the export
  and `YearCloseService.GetCloseReadinessAsync` throw `InvariantViolationException`.
  `CloseAndActivateNextYearAsync` throws too and changes nothing. The sheet of another class still loads.
- `SchoolYearResolverTests`: a nested bucket, and a grade in it, resolve to their year. `GradeSheetSeed.AddBucketAsync`
  gets `int? parentId = null`.

**Docs.** `subjects-buckets-and-participation.md` (entities, snapshots), `grades-assessments-and-averages.md`
(averages, leaf rule), `exports.md`, `school-year-lifecycle.md` (close readiness), `closed-year-lock-and-audit.md`
(year through the subject instance, not the parent), `docs/domain/README.md` (glossary: BucketTemplate,
GradeBucket; `BucketTree` as a key type).

### S3: Nested editor per class

**Domain, `Subjects/`.**

- `GradeBucketDraft` gets a trailing `IReadOnlyList<GradeBucketDraft>? Children = null`. Nesting makes a cycle or an
  unknown parent impossible to express.
- `GradeBucketDetails` gets `IReadOnlyList<GradeBucketDetails>? Children = null, bool ArchivedWithParent = false`; the
  flag is set when the row and its parent have the same `ArchivedOn`. `SubjectInstanceBuckets.Buckets` holds the top
  level. In every sibling group the active categories come first, then the archived ones.
- `BucketTemplateIssueKind` gets `TooDeep` and `ActiveUnderArchived`.
- `TooDeep` is raised for an active row only, `ActiveUnderArchived` for an active row with an archived parent.
- **Where the tree rules live:** a new internal static class `BucketLayoutRules` checks a tree of
  `BucketLayoutNode(string? Name, decimal Weight, bool IsArchived, IReadOnlyList<BucketLayoutNode> Children)`. It holds
  every rule that both layouts share: name, weight, depth, archived parent, totals and at least one active category.
  `GradeBucketLayout.Validate` maps its drafts to nodes and adds the unique names. `BucketTemplateLayout.Validate` calls
  the same class in S3 already, with flat nodes, so that the rules exist once. Its behaviour does not change, and its
  tests stay as they are. S4 only adds the children to its mapping. The public constants stay in
  `BucketTemplateLayout`.
- `GradeBucketLayout.Validate(IReadOnlyList<GradeBucketDraft>)` keeps its signature. `Position` is the index with a
  parent before its children. The findings come in this order: the findings per row, the total of the top level, the
  totals of the groups (`Position` is the group), duplicate names per sibling group. A category without an active child
  has no total to check.
- `GradeBucketService.UpdateBucketsAsync(int, IReadOnlyList<GradeBucketDraft>, CancellationToken)` keeps its signature
  and replaces the S2 refusal:
  1. Validate the tree, then load the subject instance and its buckets.
  2. Every stored bucket is listed exactly once, anywhere in the tree. New drafts are active.
  3. A bucket that is newly archived has no grade or assessment. The check runs for every row of the subtree.
  4. A stored bucket **without** a stored active child that now gets an active one has no grade or assessment. A bucket
     that is a group already is not checked, so that a group with grades from an old version stays editable.
  5. In one transaction, save level by level from the top. Set the `ParentId` value and leave the navigations alone. All
     rows archived by the save get the same time.

**App.**

- A `BucketTreeEditor` in `Features/Subjects/` holds the rows, their order and the commands, so that S4 reuses it.
  `ClassSubjectBucketsViewModel` keeps loading, saving, year lock and leave guard. `BucketTemplateRow` gets `Depth`,
  `Parent` and `Path`. The rows stay one list, indented by depth.
- **Add subcategory:** on a row without grades it adds an empty child. On a leaf with grades it performs the split
  described above, adds an empty second child and shows a hint that the existing grades stay in the first one. It is
  disabled at depth 5 in both cases.
- **Remove level:** for a group with exactly one active child. The child takes the group's place and weight. A stored
  group is archived; a new one is dropped. This undoes a split, before and after saving. It is disabled when the group
  has grades or assessments of its own, voided ones included (from a version before S0), because such a group can never
  be archived. The tooltip says so. The group then stays, and its subcategories stay editable.
- Move up and down work among siblings. Archive is disabled when a row of the subtree has grades. Restore is disabled
  while the parent is archived or is a leaf with grades, and when the restored rows would lie below depth 5.
- Each group shows its total next to its name. `BucketTemplateIssueText.Format` gets `int? rowNumber = null`; the editor
  passes the number the row shows, because archived rows are listed separately. Every row's accessible name contains its
  path and level.

**Tests.** `GradeBucketLayoutTests`: each new finding, depth 5 allowed and 6 refused, an archived row at depth 6
allowed, equal names in different groups allowed. `GradeBucketServiceTests`: a three-level tree is stored; a split
keeps every grade's and assessment's bucket and the exact averages, also at depth 4 with archived children; a group
with a graded descendant cannot be archived; the subtree gets one time; making a graded leaf a group is refused; a
bucket of another subject instance is refused at any level; a failure on a lower level rolls back everything; a locked
year is refused; in an unlocked year each audit entry of `ParentId` holds the stored id.
`ClassSubjectBucketsViewModelTests`: split, remove level, remove level disabled for a group with grades, restore with
and without `ArchivedWithParent`, leave guard, and writability that keeps typed input. A manual UI check in both
themes and languages.

**Docs.** `subjects-buckets-and-participation.md` (editing, archiving), `docs/domain/README.md` (glossary:
GradeBucket; `GradeBucketService`), `german-glossary.md`, `design-system.md` if the indentation becomes a shared style.

### S4: Nested subject template

**Domain.** `BucketTemplateDraft` gets `IReadOnlyList<BucketTemplateDraft>? Children = null`.
`BucketTemplateLayout.Validate` passes the children on to `BucketLayoutRules`. `ActiveWeightTotal` stays the total of
the top level. `SubjectDetails.Templates` becomes a list of the new `BucketTemplateDetails`, because the form needs the
same restore information as in S3. It has `int? Id`, `Name`, `Weight`, `IsArchived`, `Children` (null by default) and
`ArchivedWithParent` (false by default). `SubjectService.CreateSubjectAsync`,
`UpdateSubjectAsync` and `GetSubjectForEditAsync` keep their signatures and work on trees; the refusal of S2 goes.
`CreateSubjectAsync` and `UpdateSubjectAsync` may save the tree at once, because templates are never audited.
Templates have no grades, so no split is needed: a leaf simply gets children.

**App.** `SubjectDetailViewModel` and `SubjectDetailPage.xaml` use `BucketTreeEditor`. The onboarding is unchanged and
still creates one default category.

**Tests.** `BucketTemplateLayoutTests`, `SubjectServiceTests` (create, update, archive and restore a subtree, foreign
template at any level, missing row), `SubjectDetailViewModelTests`, and one test from the subject form's drafts through
assignment to the average.

**Docs.** `subjects-buckets-and-participation.md` (form, layout rules), `classes-cohorts-and-rollover.md` (rollover
copies the tree), `docs/domain/README.md` (glossary: BucketTemplate; `SubjectService`), the root `README.md` if
it describes grade categories.

### S5: Grade-level columns and choice of layout

**Data.** `BucketTemplate.GradeLevel` and `ClassInstance.GradeLevelOverride`, both `int?`, without index or foreign key.
Migration `AddGradeLevels` with two `AddColumn` and nothing else.

**Domain.**

- `Classes/GradeLevels` (public static): `Min = 1`, `Max = 13`, `int? FromClassName(string? name)`,
  `int? Resolve(int? gradeLevelOverride, string className)`, and `Validate(int)`, which throws.
- `ClassService.SetGradeLevelAsync(int classInstanceId, int? gradeLevel, CancellationToken)`: null returns to the name.
  An unknown class, a class that is not Active and a level outside 1 to 13 are refused. The interceptor locks and audits
  it, because `ClassInstance` has a year. It changes no subject instance.
- `RolloverService.RollClassInstanceForwardAsync` gets `int? gradeLevelOverride = null` before the cancellation token
  and stores it on the new class. The level comes from the new class. `ClassRolloverState` gets
  `int? SuggestedGradeLevelOverride`: the old override plus one, at most 13, or null without an override.
- `GradeBucketSnapshot.AddBuckets(context, subjectInstanceId, subject, int? gradeLevel)` uses the level's layout when it
  has an active template. Otherwise it uses the default layout, after `EnsureActiveTemplate`, which from now on looks at
  default templates only. `SubjectAssignmentService` resolves the level for each class separately.
- `LevelLayoutDraft(int GradeLevel, IReadOnlyList<BucketTemplateDraft> Templates)`. `SubjectDetails` gets
  `IReadOnlyList<LevelLayoutDetails> LevelLayouts` with
  `LevelLayoutDetails(int GradeLevel, IReadOnlyList<BucketTemplateDetails> Templates)`; its `Templates` holds the
  default layout only.
- `BucketTemplateDetails` gets `bool ArchivedWithLayout = false`. It is set when the level has no active template and
  the row has the latest `ArchivedOn` of that level, that is, when it was archived by the removal of the layout.
- **A removal archives the stored layout, not the edited one.** When a save leaves a level without an active template,
  `UpdateSubjectAsync` only sets `ArchivedOn` on the rows of that level that are stored as active. It ignores every
  other change to that level in the same save (name, weight, order, parent). The rows with `ArchivedWithLayout` are then
  exactly the layout that was last saved as valid, so restoring them gives a total of 100 in every group. Otherwise a
  teacher could archive one of two categories by hand, raise the other one to 100, and remove the level in the same
  save. Both rows would get the same time, and the restored layout would total 150. A row that was archived in an
  earlier save has an earlier time and stays archived.
- `SubjectService.CreateSubjectAsync` and `UpdateSubjectAsync` get
  `IReadOnlyList<LevelLayoutDraft>? levelLayouts = null` before the cancellation token. Null leaves the level layouts
  alone, which is what the form sends until S6. Each level is listed once and follows the layout rules, except that all
  its templates may be archived. A stored template cannot move to another level. All stored templates of all levels are
  listed when the argument is given.
- The callers in the App that pass the cancellation token by position are adapted.

**App.** Nothing is visible, but the rollover has to pass the level on. Without this, an S5 build that opens data from
S6 would silently drop the level of a class such as `1/2` or `Igel`, and the class would get the default layout.
`ClassChoiceRow` gets `int? GradeLevelOverride`, set from `SuggestedGradeLevelOverride` in the constructor and in
`Apply`. `SchoolYearViewModel.TryApplyChoiceAsync` passes it to `RollClassInstanceForwardAsync`.

**Tests.** `GradeLevelsTests`: every row of the name table above, plus null and blank. `GradeLevelsMigrationTests`,
built like the one of S2 with a nested layout as seed. Assignment and rollover: level layout, fallback, override
before name, unknown level, one call for classes of two levels, archived level layout, a subject with only a level
layout gets the default when it falls back. A restored assignment keeps its buckets. Renaming a class changes no
bucket. `UpdateSubjectAsync` without `levelLayouts` leaves level templates unchanged. A level with 50 and 50, of which
one row is archived by hand and the other set to 100 in the save that removes the level: both rows keep 50 and have
`ArchivedWithLayout`, and restoring them is a valid save. A row archived in an earlier save does not have it.
`SchoolYearViewModelTests`: rolling `1/2` and `Igel` forward with the stored level 1 stores level 2 on the new classes
and copies the layout of level 2; a class without a stored level gets none; level 13 stays 13. `SetGradeLevelAsync`:
allowed, refused, locked and audited.

**Docs.** `subjects-buckets-and-participation.md`, `classes-cohorts-and-rollover.md` (level, name table),
`docs/domain/README.md` (glossary: BucketTemplate, ClassInstance; `ClassService`).

### S6: Grade-level UI

- **Subject form:** a selector "Default layout" and one entry per level layout in use, with add and remove. The issue
  text names the layout it belongs to. Files: `SubjectDetailViewModel`, `SubjectDetailPage.xaml`.
  - **Remove** archives all templates of the level. Templates that are not stored yet are dropped, and so are unsaved
    changes to the level's stored templates when the form is saved (see S5).
  - **Add** depends on whether the level has stored templates. **If it has, the removed layout comes back** as it was:
    the rows with `ArchivedWithLayout` become active again, and nothing is copied from the default layout. A hint says
    so. If it has none, the layout starts as a copy of the active default layout, with new rows. After a removal that
    is not saved yet, adding brings back the rows as they were in the form.
  - The reason is that a copy would add a second set of rows next to the archived ones at every removal and addition.
    A teacher who wants the default weights again edits the restored layout.
- **Class page:** a field "Grade level" with "Automatic (5)" or "Automatic (none)" and 1 to 13. It follows the year lock
  like the name, through `ClassService.SetGradeLevelAsync`. Files: `ClassViewModel`, `ClassPage.xaml`.
- **Assigning:** when a subject has level layouts and a chosen class has no level, a notice says that the default layout
  is used. Files: `ClassViewModel`, `SubjectClassAssigner`.
- **School-year change:** each class shows the level of the new class, prefilled with the suggestion. `Apply`
  refreshes it until the teacher has changed it in the row. Files: `SchoolYearViewModel`, `ClassChoiceRow`, the page.

**Done** (issue #406). Where the text above left room, this was decided:

- Remove asks only when the layout was changed since it came into the form.
- The class page shows the grade level of an existing class only, and saves it with the name.
- Assign waits for that save while the level of the unsaved class differs and an assignable subject has level layouts,
  because an assigned subject keeps its categories.
- The notice is part of the message after the assignment, on the class page and on the subject pages.

**Tests.** View-model tests for each point above, including add after a saved removal, after an unsaved one, after a
removal in the same save as other changes to the level, and for a new level, `XamlLoadTests`, the German text tests,
and a manual UI check.

**Docs.** `subjects-buckets-and-participation.md`, `classes-cohorts-and-rollover.md`, `school-year-lifecycle.md`,
`german-glossary.md`.

### Edits to `AGENTS.md`

Agents may not change `AGENTS.md` without the owner's OK. These lines become wrong or incomplete. The edits are
collected in issue #358 and **do not go into the slice pull requests** against the integration branch. After the
owner's OK, they go into the pull request that takes the integration branch to `dev`, each together with the slice it
belongs to.

| Slice | Rule today ("Subjects and buckets", unless noted) | Edit |
|---|---|---|
| S2 | none | add: `ParentId` is written only by `GradeBucketService`, `SubjectService` and `GradeBucketSnapshot`; the parent belongs to the same subject instance or subject |
| S2 | none ("Grades and assessments") | add: grades and assessments are recorded only in a bucket without an active child |
| S3 | "checks it with `GradeBucketLayout` (the template rules plus unique active names)" | **wrong from S3 on:** the names are unique among siblings, and each sibling group totals 100 |
| S3 | "A bucket is removed only by archiving it …, and only while it has no grade or assessment" | incomplete: this includes its descendants, and the whole subtree is archived |
| S5 | "A GradeBucket is a snapshot copied from the BucketTemplates" | incomplete: of the class's grade level, or of the default layout |

## For the owner: decisions that are hard to reverse

Please confirm or change these. S2 to S6 do not reach `dev` before that.

1. **Weights are relative to the parent** (S2). In "30 % oral > 50 % lessons", lessons are 50 % of oral, not of the
   subject. A later change would convert stored numbers, also in closed years.
2. **A missing grade moves its weight to the siblings only** (S2). Without a poem grade, the other oral categories share
   its weight and oral keeps its 30 %. The alternative, spreading it over the whole subject, gives other averages.
   Changing the rule later changes grades that were already shown.
3. **Grades belong to the lowest level** (S2). A divided category takes no grades itself. Existing grades stay
   together in the first subcategory and are not distributed.
4. **The columns stay** (S2, S5). They are nullable and harmless while unused, but a released migration is not taken
   back. Once a teacher has saved a nested layout (S3), older versions must not be used with that data. Versions before
   S0 do not notice it and show wrong averages.
5. **A grade level replaces the whole layout** of a subject (S5). There are no partial differences, so a change to the
   default layout does not reach a level that has its own.
   **It does not reach subjects that are already assigned either:** a new or changed level layout applies to later
   assignments and to the next rollover. Classes that already have the subject keep their categories, and the teacher
   changes them class by class.
6. **The class name decides the level when it is unambiguous** (S5). For `1/2` or `Igel` the teacher chooses it. A
   mixed-age class has one weighting for all its students.
7. **At most five levels of categories** (S2). #346 asks for any number of levels. The database allows it; the app stops
   at five so that the grade sheet and the editor stay readable. The limit can be raised later without a migration, but
   not lowered once deeper layouts exist.

Easy to change later: the path separator, the level range, the texts, and an added
database constraint.

## Consequences

- The grade sheet and the export get one more column per group. Flat layouts look the same as before.
- Whole percents cannot divide a category into three equal parts; 33, 33 and 34 is the closest, as today.
- `SortOrder` and `ParentId` are written together. Code that lists categories must use `BucketTree`, not only
  `SortOrder`.
- The parent rule rests on the Domain alone. Code that writes `ParentId` outside `GradeBucketService`, `SubjectService`
  and `GradeBucketSnapshot` breaks that guarantee.
- A level layout created during a school year reaches only subjects assigned afterwards and the next rollover. Classes
  that already have the subject are changed in their own editor.
- After S0, going back to an older version ends with a message instead of a running app. The way back is a backup.

## Not part of this decision

- Moving existing grades between categories, and copying a class's layout back to the subject.

## Revisit when

- The owner decides otherwise on a point above.
- Teachers of mixed-age classes need a weighting per student.
- Another change rebuilds `GradeBuckets` or `BucketTemplates` anyway. Then the database constraint can be added.
