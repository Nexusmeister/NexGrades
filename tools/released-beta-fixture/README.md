# Fixture of `ReleasedBetaUpgradeTests`

Writes `school.sql` (the schema, the migration history and every row of a database) and `school.answers.txt` (every
average, proposal, final grade and export cell) with the services of a released build. The data is synthetic and the
same on every run.

The committed fixture comes from commit `ed7233498dd45662af915b82ee2dc72913ba1376`, released as
`v0.1.0-beta.190`. Only the 10 newest betas keep their tags, so use the commit.

From the repository root (PowerShell or Git Bash):

```sh
git worktree add --detach ../nexgrades-released ed7233498dd45662af915b82ee2dc72913ba1376
dotnet run --project tools/released-beta-fixture -p:Released="$(pwd)/../nexgrades-released" -- seed fixture-out
```

Copy the two files from `fixture-out` to `src/NexGrades/NexGrades.Tests/Data/Migrations/ReleasedBeta/`, then remove
`fixture-out`, `tools/released-beta-fixture/bin` and `obj`, and the worktree.

- Replace the fixture only for another released build. A released migration is never edited: if the test fails after a
  change, fix the change.
- To see what a released build does with a database (for example one that a newer build has upgraded), use
  `-- open <database> <answers file>` instead of `seed`. Use a copy, never real data.
- `v0.1.0-beta.166` (commit `e0924a8`) wrote the same rows. Its answers differ for one student with an average of
  exactly 2.495, which builds before the exact arithmetic (#357) showed as 2.49.
