# Workflow retrospective

A running log of what the agent workflow (lead, `issue-orchestrator` and the role agents) learned from each
merged pull request. Its purpose is to find repeated friction and fix it in the agents, skills or docs, instead
of paying for the same mistake again.

## Where entries come from

- The `issue-orchestrator` has `docs-writer` (haiku) write the entry inside the issue's own pull request, from its
  "Workflow notes", once the review says "Ready to merge".
- The lead adds its own findings from `verify-and-merge` before the merge, the same way, in the same PR.
- This is one file. When two open PRs both add an entry, the one that merges second merges `origin/dev` and
  `docs-writer` (haiku) resolves the conflict, keeping both entries, newest first.
- After the merge, the lead checks the log for repeats with the `retrospective` skill
  (`.claude/skills/retrospective/SKILL.md`). That check is the authoritative one; the lead corrects the entry's
  "Repeat check" line in the next docs change, never in a PR of its own.

## Rules

- **No pupil data.** No names, grades, note text or record ids, in an entry or anywhere else in this file.
- **Entry format.** One entry per PR, newest first, under "Entries":

  ```markdown
  ### YYYY-MM-DD: PR #<pr> (issue #<n>) <short title>

  - **Cost and friction:** what went wrong or cost extra: blocked agents, retries, review findings a role should
    have caught, repeated fixes. Write "none" if nothing did.
  - **Lessons:** what to do differently, in one line each.
  - **Repeat check:** earlier entries with the same lesson (PR numbers), or "none". Filled in before the merge from
    the log as it is then; the lead's check after the merge is authoritative and corrects it in the next docs
    change.
  ```

- **Escalation.** A lesson that appears in two entries is a repeat. The lead then proposes an issue that changes
  an agent, a skill or a docs file, and opens it with the owner's OK. Nothing in `.claude/` or `AGENTS.md`
  changes without the owner's OK.

## Entries

### 2027-01-02: PR #PRNUM (issue #358) Agent rule updates for the merged work

- **Cost and friction:** parts of the collected wording were no longer true against the code when the owner approved
  it: the UI test project does reference Domain and Data, the migration lock has a second proof outside WAL mode, and
  the CI smoke start already requires a window.
- **Lessons:** check collected rule proposals against the code at the time they are applied, not when they were
  written.
- **Repeat check:** none.

### 2027-01-01: PR #423 (issue #374) UI tests of the end of a school year and of a closed one

- **Cost and friction:** four of the first seventeen tests failed because of the tests themselves: a row name without the
  date it ends with, an empty list taken for a hidden one, an assertion that ran a second time in the opposite state. One
  check of "cannot be changed" passed only because it did not find the row at all. Found on the way: #412, #413, #415,
  #417 and #419, three of them only visible in screenshots or in the UI Automation tree.
- **Lessons:** a check that something is *not* offered first proves that the thing it looks at is there. Look at the
  screenshots of a green run too, in both themes. The review found three scenarios marked automated of which a part had
  no assertion: compare each clause of the expected result with an assertion before setting the status.
- **Repeat check:** the first lesson is like #403 (a UI test too weak to fail); seen red once would have shown it.

### 2027-01-01: PR #427 (issue #420) Move joined dates with the planned year's start

- **Cost and friction:** the close readiness check had the same "not started yet" gap as the rollover,
  found by the review of #421; both now use one rule.
- **Lessons:**
  - When a stored date moves into the future, check every filter that compares it with the clock.
- **Repeat check:** PR #421.

### 2027-01-01: PR #424 (issue #413) Let a screen reader read and hear every InfoBar

- **Cost and friction:** one build retry: an analyzer rejects `Dispatcher.BeginInvoke`, and the deferral it was for
  turned out to be unnecessary. Two CI fix rounds for the new tests, which run only in CI: a peer reports
  an element only while it is shown, and WPF-UI collapses a closed bar.
- **Lessons:** a WPF-UI control without an automation peer gets an app subclass and a source rule that bans the
  original, so the fix cannot be skipped in a new view.
- **Repeat check:** none.

### 2027-01-01: PR #426 (issue #417) Readable Transparent buttons in the dark theme

- **Cost and friction:** the cause was not the missing foreground the issue pointed at: the implicit style of the #289
  template copy had no base style at all. It took three probe pushes to CI to see it, because WPF cannot run on Linux
  and the screenshot artifacts cannot be downloaded here.
- **Lessons:**
  - A test of a restyled control must check resolved values, not only the template.
  - Check-run job logs are readable, so a temporary failing test can report what WPF resolves on the Windows runner.
- **Repeat check:** none.

### 2027-01-01: PR #422 (issue #410) Say when the class or School year page could not be loaded

- **Cost and friction:** the review of #411 found that the readiness fix covered only the failing check, not an
  earlier read failing on a revisit.
- **Lessons:**
  - A state that a failed read makes unknown is reset by every catch that can skip the read, not only by its own.
- **Repeat check:** #411 (check every place that reads an empty or old result as an answer).

### 2027-01-01: PR #421 (issue #415) Rolled-forward students join on the first day of the new year

- **Cost and friction:** a first version carried every student who had not left, which broke an existing test; the
  rule was narrowed instead. One pause at a usage limit. No nested agents: one agent did all role steps.
- **Lessons:**
  - When a stored date moves into the future, check every filter that compares it with the clock.
- **Repeat check:** none.

### 2027-01-01: PR #414 (issue #412) Show the buttons of the lock bar and the update notice

- **Cost and friction:** the buttons to unlock a closed year on a page had been missing since they were added, through a
  review, two redesigns and two accessibility passes. The unit tests looked at the logical tree and the command, where
  the button exists; only a UI test that wanted to press it found out. The first report overstated the effect, because
  the same action on another page had not been looked for; it was corrected within minutes.
- **Lessons:** a control that has to be seen is tested in the visual tree or through UI Automation, never in the logical
  tree. Before content goes into a library control, check that its template shows it. Before a severity is stated,
  search the app for a second way to the same action.
- **Repeat check:** none.

### 2027-01-01: PR #411 (issue #370) Report and log the remaining view model failures

- **Cost and friction:** App tests cannot run on Linux, so they were checked by CI only. A failed readiness read
  turned out to show the "all clear" text with Continue enabled, which the issue did not name.
- **Lessons:**
  - When adding a failure path, check every text and command that reads the empty result as an answer.
- **Repeat check:** none.

### 2027-01-01: PR #409 (issue #381) Fail the tests when a new migration rebuilds a table

- **Cost and friction:** one retry when showing the failure: a changed maximum length produces no SQL on SQLite, so
  the first temporary migration rebuilt nothing. No CI fix rounds.
- **Lessons:**
  - To show that a migration check fails, change the column type or add a foreign key, not a length limit.
- **Repeat check:** none.

### 2027-01-01: PR #407 (issue #374) UI tests: unblocked grade scenarios and review minors

- **Cost and friction:** none; green in the first CI run.
- **Lessons:** when a defect gets its fix, its blocked scenario and the review minors fit into one small PR before the
  next part starts.
- **Repeat check:** none.

### 2027-01-01: PR #403 (issue #397) Wrap the final grade and long texts on the student page

- **Cost and friction:** the reported label had siblings: grade rows and the School year messages had the same
  horizontal `StackPanel`, which no review had caught.
  The review found a category name left unwrapped, untested School year messages and a UI test too weak to fail.
- **Lessons:** text that can be long never sits in a horizontal `StackPanel`; check new layouts at 900 x 600 in German.
  A layout test asserts that a text is not cut off, not only that it lies in its list, and is seen red once.
- **Repeat check:** none.

### 2026-12-31: PR #382 (issue #376) Recover from a migration killed midway

- **Cost and friction:** the issue said that a killed migration leaves the data unchanged and only the lock behind. It
  had been killed at one point only. Killing it before every command showed that a table rebuild commits in several
  steps, so removing the lock alone would have turned the hang into a start that fails every time and names a backup of
  the half-changed database. One wrong assumption about which EF Core command releases the lock cost two test rounds.
  The first mutation run was worthless, because the build had failed and the old test assembly ran. The first CI runs
  failed on Windows in a different set of tests each time: for some milliseconds after a kill, Windows still maps the
  `-shm` file, and the next connection gets an I/O error. Three diagnostic pushes were needed to see the extended error
  code. It was a real gap in the new code as well, not only in the tests.
- **Lessons:** kill or fail a multi-step operation at every step, not at one, before stating what it leaves behind.
  Stop a mutation run when the build fails, so that it never tests an old assembly.
  Log `SqliteExtendedErrorCode`, not only the message, when a SQLite error is to be explained. Turn a timing failure
  into a test that creates the state on purpose, here by mapping the file. Test several starts at once with real
  processes and the connection string of the app: the tests ran with `Pooling=False`, and so missed that two starts
  block each other through pooled connections (found in the review). A file that outlives a failed run is stale by
  default: check that it still holds before giving advice based on it.
- **Repeat check:** none.

### 2027-01-01: PR #402 (issue #399) Show where the data is instead of a folder choice with no effect

- **Cost and friction:** none so far; one build round for a using directive that became unused.
- **Lessons:** when a view model loses its last observable property, drop the toolkit using with it.
- **Repeat check:** none.

### 2027-01-01: PR #394 (issues #385, #388) Grade sheet: unsaved input in the assessment forms and details

- **Cost and friction:** one review round. The first version saved the typed details only together with a changed grade;
  the same, an invalid or a refused grade still lost them.
- **Lessons:** for input that gets lost, check every way to end the edit (Enter, Tab, click) and every outcome of the
  save (changed, unchanged, invalid, refused), not only the one in the issue.
- **Repeat check:** none.

### 2027-01-01: PR #398 (issue #392) UI Automation and open dialogs

- **Cost and friction:** the issue asks for two things that do not fit together: nothing behind a dialog can be
  activated, and no enabled state changes. WPF refuses a call on a held element only when it is disabled.
- **Lessons:** read the WPF-UI source for a built-in switch first (`IsDisableSiblingsEnabled`), then check it against
  what must not change.
- **Review:** the refresh of the peer relied on its control type, and the test reset the cache itself, so it could not
  show that; the Back refusal was tested only where the leave prompt already swallows Back.
- **Repeat check:** "read the WPF-UI source first" also in PR #379.

### 2027-01-01: PR #396 (issue #378) One highlighted sidebar entry

- **Cost and friction:** none. The UI test was pushed alone first, to see in CI that it fails without the fix.
- **Lessons:** what UI Automation does not tell (a highlight) can be read from the screen; prove such a test red once.
- **Repeat check:** none.

### 2027-01-01: PR #393 (issues #384, #386) Grade sheet: category and edit form of assessments

- **Cost and friction:** none.
- **Lessons:** replacing the items of a combo box clears a two-way bound selection, so read the old selection first.
  A view-model test passes either way; the test needs the real control.
- **Repeat check:** #391 (only a test with the real control shows it).

### 2027-01-01: PR #389 (issue #374) UI tests for grades

- **Cost and friction:** the UI tests run only in CI, so every look at the app cost a run of five to eight minutes.
  The first run timed out: the check of the click target trusted `AutomationElement.FromPoint`, which also returns
  clipped elements that are not visible. Suspected defects were confirmed with temporary probe tests that print what
  they saw, in three runs; one crash hid the results of the probes after it until each probe started its own app.
  `dev` moved three times while the final runs were collected, and each merge needed new runs.
- **Lessons:** read the code for suspected defects first, then probe several in one run, each in its own app session.
  Write the expected result from the domain pages before looking at the app; six defects came out of that.
- **Repeat check:** PR #368 (App tests cannot run in the Linux container and are left to CI).

### 2027-01-01: PR #391 (issue #383) Crash when a grade cell is emptied with voided grades shown

- **Cost and friction:** none. The probable cause in the issue was right; a red CI run with the real grid gave the same
  stack trace before the fix.
- **Lessons:** a write that runs inside a `DataGrid` commit must not replace the grid's rows or columns. View-model
  tests cannot show this; `GradeSheetPageHost` drives the real page and grid in a test.
- **Repeat check:** none.
### 2026-12-31: PR #379 (issues #362 and #328) Sidebar entries for UI Automation clients

- **Cost and friction:** one red CI round. A new keyboard test assumed that the arrow keys move between sidebar entries;
  they never did. A temporary commit ran the original and the new list in one CI run and showed the same keyboard
  behaviour in both. A template comparison test also counted read-only state as a setting.
- **Lessons:** read the decompiled WPF and WPF-UI peers first; they showed the cause and that a fix on the entry alone
  (#328) would have had no effect. Before a test pins "behaves as before", measure what it did before.
- **Repeat check:** the "check the running app before building on it" lesson repeats PR #360.

### 2026-12-31: PR #372 (issue #364) Classes page: stretched action buttons

- **Cost and friction:** none. The look can only be checked on Windows.
- **Lessons:** a button beside a taller element needs a `VerticalAlignment`; a XAML source test now checks rows with a
  labelled field.
- **Repeat check:** none.

### 2026-12-31: PR #373 (issue #369) Student page: a failed notes load is logged

- **Cost and friction:** none.
- **Lessons:** none.
- **Repeat check:** none.

### 2026-12-31: PR #371 (issue #367) School year page: failed loads are logged

- **Cost and friction:** none. One implementing agent without nested roles; `NexGrades.App.Tests` compile on Linux
  but run only in CI. The end-of-year flow's catches also missed `DbException` and `InvalidOperationException`, so a
  real read failure would have passed them.
- **Lessons:** when adding logging to a load, check that the catch covers what a read can throw.
- **Repeat check:** PR #207 (load catches that miss `DbException`), already a rule in the issue-orchestrator.
### 2026-12-31: PR #368 (issue #365) Tree-aware category reads

- **Cost and friction:** one build round after the first App changes (an unresolved XML cref, a missing using in a
  test, a method over the analyzer length limit). The App tests and the smoke start could not run in the Linux
  container and were left to CI. Nested view-model tests had to apply a nested sheet directly, because the database
  cannot hold a parent before the next slice. The first CI run failed one App test: the new combo box item style
  was added to the style test, but the sample item of that test lacked the property the style binds.
- **Lessons:** to prove that a refactor changes nothing, dump the output of every consumer for seeded data on the
  unchanged branch first, then compare.
  A new case in an App test that cannot run locally needs its fixture read, not only its attribute line added.
- **Repeat check:** none.

### 2026-12-31: PR #360 (issue #359) UI test harness

- **Cost and friction:** two red CI rounds. The design-system page said sidebar entries support the
  `SelectionItem` pattern; in the running app they offer none (#362), which only the UI Automation tree printed by the
  failed job showed. One commit was pushed with a compile error because the build check's output was not read before
  committing. Artifacts cannot be downloaded from the agent's container, so the job prints screenshots into its log
  on a manual run.
- **Lessons:** make a UI test print what it saw on failure before the first CI run. Check a documented UI Automation
  behaviour against the running app before building on it. Commit only after reading the build result.
- **Repeat check:** none.

### 2026-12-31: PR #366 (issue #363) Two decimals for averages in the class overview export

- **Cost and friction:** one agent did every role, because nested agents do not work here. The App tests cannot run
  in the Linux container; a scratch project that compiled the writer and its tests against a text stub checked the
  new test, red on the old format and green on the new one.
- **Lessons:** an App class without WPF dependencies can be tested on Linux before CI by linking its files into a
  scratch project.
- **Repeat check:** none.

### 2026-12-31: PR #361 (issue #357) Exact average arithmetic

- **Cost and friction:** none so far. One analyzer finding in a new test, fixed before the first commit. The App
  tests and the smoke start could not run in the Linux container and were left to CI.
- **Lessons:** a calculation that rounds at the end must not take already divided `decimal` values as input.
- **Repeat check:** none.

### 2026-12-31: PR #354 (issue #346, also #344 and #345) Design record for nested grade categories and grade levels

- **Cost and friction:** one agent did every role, because nested agents were not available. No code and no UI check.
  Throwaway tests against copies of the repository settled four questions that reading alone had left open: how EF
  rebuilds a table for a self-referencing foreign key, what an interrupted rebuild leaves behind, what the current
  version does with a newer database, and what the audit records for a parent saved together with its child. Three of
  the answers changed the proposal. One review round: the reviewer repeated the experiments and found one major gap, a
  rollover in the S5 build that dropped a class's grade level stored by S6, and ten minor points, all settled in the
  record. The lead moved S2 to S6 to an integration branch until the owner confirms.
- **Lessons:**
  - Generate and run a planned migration on seeded data before a design record fixes the schema, and interrupt it once.
  - Because `dev` is released at every merge, check for each slice what an earlier slice's version does with the data
    of a later one. Check its writes as well as its reads, and slices without a migration too.
- **Repeat check:** none found; the lead's check after the merge is authoritative.

### 2026-12-31: PR #356 (issue #355) Refuse a database from a newer version

- **Cost and friction:** one review round, "Ready to merge" with minors only, all fixed: the message text did not cover
  beta users, two cases rested on EF behaviour without a test, and a docs list held a duplicate. One implementing agent;
  no role agents, because nested agents do not work in this session. `NexGrades.App.Tests` and the smoke start cannot run
  in the Linux container and rest on CI. The PR waited for PR #353 to get a smoke start.
- **Lessons:** a guard for older versions has to ship before the schema change it guards, so it went in on its own.
- **Repeat check:** nested agents not working, also in PR #353 and PR #352.

### 2026-12-31: PR #353 (issue #350) Smoke start in CI

- **Cost and friction:** nested agents did not work, so one agent did every role; the reviewer runs afterwards. `dev`
  failed restore with NU1903, so the first proof runs used a throwaway branch that also carried the pending package
  bump, and `dev` was merged in once PR #352 had fixed it. Deleting that remote branch was refused with HTTP 403. The
  artifact could not be downloaded from the container. No CI fix round for the change itself. The App smoke start does
  not apply (no App change). The review found a major: the window count was only printed, so a start that hung before
  its window passed. A shared scratch file name let another agent's text overwrite this PR's body for a short time.
- **Lessons:**
  - Publish a CI result as an annotation too, so an agent can read it without downloading logs or artifacts.
  - Do not plan on deleting a remote branch from a cloud session.
  - A gate must require the sign of success, not only the absence of errors.
  - Use a scratch folder per issue.
- **Repeat check:** none.

### 2026-12-31: PR #352 (issue #351) Pin YamlDotNet to clear NU1903

- **Cost and friction:** a new advisory failed the audit on every branch and blocked all other work. Dependabot PR #348
  had the fix but could not be merged, because its SonarCloud check suite stayed queued with no run, so the change was
  made again in this PR. One implementing agent; no role agents, because nested agents do not work in this session.
- **Lessons:** when a required check never starts on a Dependabot PR, carry the same change in a normal PR instead of
  waiting.
- **Repeat check:** none.

### 2026-12-11: PR #341 (issue #338) Grade sheet detail panel: Save and Void hidden at default window size

- **Cost and friction:** no CI fix rounds. Two review rounds (reviewer, sonnet). The first gave "Ready to merge"
  with three in-scope minors, all fixed: the page `MinHeight` was too low, the empty-state row reserved space it did
  not need, and a captured minimum height was fragile. The second round gave "Ready to merge". The lead's late
  finding, that Restore went out of view after a void because the scroll offset persisted, came in mid-run and needed
  a second ui-designer pass with live UI Automation verification. The first designer pass could not reach the voided
  state live. Other agents' NexGrades windows at the same screen position risked stray clicks, so the checks used
  UI Automation `InvokePattern` instead of mouse clicks. The page-height binding was needed because the navigation
  shell measures pages with unbounded height. A design-system test for 4-multiple spacing caught `Margin 0,14`.
  Role-agent runs: ui-designer (sonnet) 3, reviewer (sonnet) 2 and docs-writer (haiku) 1. No architect, tester or
  csharp-coder. The smoke start passed at both layout commits.
- **Lessons:**
  - Verify a state that only appears after an action (here a voided grade) live before the handback, and have the
    brief name it; a pass that cannot reach the state must say so.
  - After any action that changes the content height, check the scroll offset, because a stale offset can push the
    action buttons out of view.
  - Use UI Automation patterns (`InvokePattern`) instead of mouse clicks when other agents' app windows may share the
    screen position.
  - Brief the ui-designer that the navigation shell measures pages with unbounded height, so a page's height binds to
    the space it is given instead of a fixed value.
  - Use spacing values that are multiples of 4, and run the design-system test before the handback.
- **Repeat check:** the stray-click lesson repeats PR #334 and PR #335 (address the app by its own process id), so the
  lead should weigh it under the Escalation rule. The late-finding lesson is close to PR #319 and PR #330 (cover the
  paths on the first run, not after review), so the lead should weigh it under the same rule. The unverified-state
  lesson is close to PR #330 and PR #287 (name the checks that did not run). The scroll-offset, unbounded-height and
  spacing lessons are new.

### 2026-12-11: PR #340 (issue #339) Row-limited active-years query needs an OrderBy

- **Cost and friction:** no CI fix rounds. One review round (reviewer, sonnet) with no blockers or majors and three
  minors, all recorded as no action. The tester's mutation check ran `git checkout`, which wiped the csharp-coder's
  uncommitted fix, and the lead restored it by hand. The fix itself was one `OrderBy(Id)` on the `Take(2)` active-years
  query in `ClassService.CreateClassAsync`, the only EF query that triggered the row-limiting warning. The change also
  added a test guard that makes that warning throw in `SqliteTestDatabase`, and two tests. The smoke start passed,
  with only the expected migration PRAGMA warning. Role-agent runs: about 5, csharp-coder (sonnet), tester (sonnet),
  reviewer (sonnet) and docs-writer (haiku).
- **Lessons:**
  - Never use `git checkout` to restore files in a worktree that has uncommitted work.
  - Commit the worktree before a mutation check, so a restore cannot lose work.
- **Repeat check:** the commit lesson repeats PR #281, PR #291 and PR #324 (commit the worktree before a long run, so
  a cut-off loses nothing), so the lead should weigh it under the Escalation rule. The `git checkout` lesson is new as
  a wipe, but PR #262 was denied a `git checkout -p`, and PR #272 had a mutation script that damaged files. Both are
  related, not the same lesson.

### 2026-12-11: PR #337 (issue #308) Grade sheet detail panel: mouse click cleared the selected cell

- **Cost and friction:** no CI fix rounds and no denied actions. One review round (reviewer, sonnet) gave "Ready to
  merge" with only minors, all recorded as no action. The root cause was that the `DataGrid` resets `CurrentCell`
  when focus leaves, so a mouse click on Void, Restore or Label cleared the selected cell. The csharp-coder (sonnet)
  found it with a temporary trace, ran the real-mouse GUI check before and after the fix itself, and wrote the test.
  Role-agent runs: 3, csharp-coder (sonnet), reviewer (sonnet) and docs-writer (haiku). Clock and sleep calls in the
  harness return instantly, so the waits needed deadline-based loops.
- **Lessons:**
  - Reproduce a UI bug that depends on real input with a real mouse, before and after the fix, not with a
    programmatic call.
  - Find a UI root cause with a temporary trace, and confirm it by behaviour, before the fix is briefed.
  - Wait for role agents with deadline-based loops, not counted sleeps.
- **Repeat check:** the confirm-by-behaviour lesson is close to PR #324 (confirm a root cause by observed behaviour
  before the fix is briefed), so the lead should weigh it under the Escalation rule. The real-mouse lesson is new.
  The deadline-loop lesson repeats PR #196 and later entries; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-11: PR #336 (issue #311) Accessibility residuals: UI Automation names of list items and voided grade cells

- **Cost and friction:** no retries and no CI fix round. One review round (reviewer, sonnet) gave "Ready to merge"
  with no findings. The coder first guessed that a `ContentPresenter` `ItemContainerStyle` might not reach UI
  Automation. The tester checked the guess through real `ItemsControlAutomationPeer` children, and it works; a
  mutation check confirmed that the test fails when the style is removed. Pages are not loaded in the unit tests, so
  a missing style attribute on a page was caught only by a grep check. docs-writer (haiku) noticed that an XML doc
  comment on a converter was slightly narrower than the code. Role-agent runs: 6, all on sonnet or haiku:
  csharp-coder, ui-designer, tester and reviewer (sonnet), and docs-writer (haiku) twice. No architect. Merging
  `origin/dev` needed a re-verify and a repeated smoke start.
- **Lessons:**
  - Confirm a guessed UI Automation path with a test on real peers before the brief commits to it.
  - Cover a page's XAML attribute with a loaded-page test or a scan test, because unit tests do not load pages.
  - Have docs-writer check each doc comment's stated range against the code it describes.
  - After a merge of `origin/dev` that touches App code, repeat the smoke start at the merged head before the push.
- **Repeat check:** the peer-probe lesson repeats PR #327 (probe real UI Automation peers before building a custom
  one), so the lead should weigh it under the Escalation rule. The doc-range lesson is close to PR #226, PR #230
  and PR #263 (docs must match the code), and PR #272, PR #278 and PR #291 (stale doc sentences), so the lead
  should weigh it under the same rule. The merge-then-smoke lesson repeats PR #326, so it goes to the lead under the
  Escalation rule. The page-coverage gap is related to PR #334 (XAML tests must realize items), but it is a
  different gap.

### 2026-12-11: PR #335 (issue #307) Back navigation lost the class id: shell recorded no view model

- **Cost and friction:** Issue reopened after PR #319 because its tests used fake pages bound DataContext = view
  model, copying the shell's lookup expression, while every real page binds DataContext = this; the unit tests
  could not see the bug. One agent run was cut off by a usage limit and resumed from partial files. Another
  orchestrator's UI automation briefly drove this worktree's app by process name, so the GUI after-check was redone
  with the own PID. The fix also made the leave guard run for the first time on real pages, which needed a
  review of all self-leaving callers. Two review rounds: none needed beyond one pass (no blockers).
- **Lessons:**
  - A test that copies production wiring cannot catch a mismatch in it; drive the real handler (MainWindow) with
    pages shaped like the real ones.
  - UI automation must address its own process id, never a process name.
  - A bug fix that revives dead code (the leave guard) needs a caller review.
- **Repeat check:** none.

### 2026-12-11: PR #334 (issue #331) Student page crashed when a note item was realized

- **Cost and friction:** a style regression crashed the app only when a note item was realized. The style used
  `TargetType` `ListViewItem`, but the WPF-UI container is `ui:ListViewItem`. The regression came with the
  accessibility and dark-theme work in PR #317 and PR #327. The XAML load tests ran with empty lists, so they missed
  it. The orchestrator waited a long time on role agents, because counted sleeps returned instantly in this harness
  (the wall clock advanced far less than the loop counts). A first tester run was cut off by a usage limit and had to
  be resumed. During the manual UI Automation check, `Get-Process NexGrades.App | Select -First 1` picked the app of
  another worktree (issue-307) for some steps. Review: no blockers or majors, four minors, no action.
- **Lessons:**
  - XAML tests must realize items (use non-empty lists) for any `ItemContainerStyle`.
  - Verify a style's `TargetType` against the generated container type of WPF-UI controls.
  - In UI Automation helper scripts, address the app by the PID of the process you started, as returned by `Start-App`.
  - Wait for role agents with date-checked loops, not counted sleeps.
- **Repeat check:** the counted-sleep waiting lesson repeats earlier entries (e.g. PR #196, #219, #226, #233, #234,
  #238, #240, #255, #257, #262); the UIA PID lesson and the item-realizing-tests lesson are new.

### 2026-12-11: PR #333 (issue #332) Classes page snackbar icon: SymbolRegular.Info32 rendered as the letter Y

- **Cost and friction:** no CI fix round. A tester run was cut off by a usage limit. A fresh tester resumed from the
  worktree state, and the orchestrator ran the mutation check and the CI-equivalent checks itself. No test covered the
  snackbar icon sizes before this PR. One review round at 85080dc gave "Ready to merge" with no blockers or majors
  and one in-scope naming minor: the scan test was named for snackbar icons but scanned every icon. It was fixed by a
  rename commit, and the re-review at 7c56a25 gave "Ready to merge". A shared-helper duplication minor was recorded as
  no action. Role-agent runs: 6, all on sonnet except docs-writer (haiku). No architect, because the lead skipped it
  for a mechanical change.
- **Lessons:**
  - Pin an icon rule with a source-scanning test (here, every `SymbolRegular` ends in 24) when a symbol size is
    wrong, so a bad icon fails a test instead of rendering a letter.
  - After a usage-limit cut-off, check the worktree, then let a fresh run resume from it; the orchestrator can run
    the mutation check and CI-equivalent checks itself.
  - Name a scan test for the full scope it checks.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291, #293, #316, #320 and #323, so
  the lead decides under the Escalation rule. The worktree-check lesson repeats PR #323 (check the worktree before
  re-running a role), so the lead should weigh it under the same rule. The icon-rule test and the naming lesson are
  new.

### 2026-12-11: PR #330 (issue #329) Grade sheet cells: UIA name should identify the column, not only the student

- **Cost and friction:** no CI fix rounds. Two review rounds. The first (reviewer, sonnet) gave no blockers or
  majors and three minors, all fixed in scope: a placeholder dash that should read as empty, a missing grid test
  for editable and final-grade cells with a live change, and a XAML comment. The second round was clean. The tester
  should have covered the editable and final-grade cells on its first run, so review had to find that gap. A
  mutation check was denied by the auto-mode classifier because it ran on an uncommitted file, and it was not
  retried. The UI Automation end-to-end check with the helper did not run, because it needs seeded grade data; a
  DataGrid unit test covers the wiring instead. Role-agent runs: 9, csharp-coder (sonnet) 2, tester (sonnet) 2,
  docs-writer (haiku) 3 and reviewer (sonnet) 2. The orchestrator's waits were slow, because background sleeps
  return instantly in this harness.
- **Lessons:**
  - Brief the tester to cover every editable and final-grade cell, and every live change, on its first run.
  - Report a denied mutation check to the lead; do not retry it in another form.
  - Name in the PR any manual check that did not run, and what covers it instead.
  - Put the test data that a manual check needs (seeded grades here) in the brief, so the check can run.
- **Repeat check:** the tester-coverage lesson repeats PR #319 (cover the paths on the first run, not after review),
  so it goes to the lead under the Escalation rule. The denied-check lesson repeats PR #262, PR #290, PR #291 and
  PR #301 (report a denial, do not work around it), so it goes to the lead under the same rule. The unrun-check
  lesson repeats PR #287 (say which checks did not run), so it goes to the lead too. The test-data lesson is new.
  The wait lesson repeats PR #196 and later entries, including PR #327 and PR #325; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-11: PR #327 (issue #311) Accessibility: UI Automation names and ids

- **Cost and friction:** no CI fix rounds. One review round (reviewer, sonnet) with no blockers or majors; the
  reviewer found minors only. The stale-UIA-tree bug turned out to be our own view model replacing the subjects
  collection after a joined-date save. Sleep-based waiting rounds in the orchestrator returned instantly, so the
  waiting needs real date-checked loops. About 6 role-agent runs: architect, csharp-coder, ui-designer, tester,
  docs-writer (sonnet and haiku) and reviewer (sonnet).
- **Lessons:**
  - Probe real UI Automation peers in a throwaway test before building a custom peer: the designer found the
    cell-name fallback unnecessary.
  - A view-model reload after a small edit should not rebuild unrelated collections.
  - WPF-UI `NavigationViewItem` has `SelectionItem` but no `Invoke`, tracked in #328.
- **Repeat check:** none.

### 2026-12-11: PR #326 (issue #314) Class edit: name and Save stay enabled for a rolled-forward class and fail with a generic message

- **Cost and friction:** no CI fix rounds. One review round (reviewer, sonnet) with no blockers or majors and three
  out-of-scope minors, all recorded as no action. A test owned by the tester broke when the planned exception
  subtype was added, and the tester fixed it. csharp-coder split a method to satisfy MA0051 instead of suppressing
  the analyzer. One unrelated App test, `UpdateSettingsViewModelTests` (the toggle snackbar), failed once and passed
  on rerun. Role-agent runs: architect, csharp-coder, ui-designer, tester and reviewer (sonnet), and docs-writer
  (haiku) twice, one of them for this entry. Merging `origin/dev` before the push touched App XAML, so the smoke
  start was repeated at the head.
- **Lessons:**
  - When a planned exception subtype is added, have the architect list the existing tests that match the base
    type, so the tester updates them in the same run.
  - Brief csharp-coder to split a method that reaches MA0051, not to suppress the analyzer.
  - After a merge of `origin/dev` that touches App code, repeat the smoke start at the merged head before the push.
  - Name an unrelated test that fails once, with its rerun result, in the handback.
- **Repeat check:** the MA0051 lesson repeats PR #235 and PR #280, so it goes to the lead under the Escalation rule.
  The exception-test lesson is new. The merge-then-smoke lesson is related to PR #276 and PR #278 (smoke start at two
  commits), but it is a different lesson. The flaky-test lesson is related to PR #319 (one App test run failed once),
  but that cause was an overlapping format run, so it is a different lesson.

### 2026-12-11: PR #325 (issue #321) School year page secondary text

- **Cost and friction:** no CI fix rounds and no denied actions. One reviewer pass (sonnet) at 01ecc04 gave no
  findings. The issue said "roughly 13" occurrences; the page has 12, found by Grep before the edit. Waits on
  background sleeps returned at once in this harness, so the run waited on agent notifications instead. About 4
  role-agent runs: ui-designer (sonnet) 1, reviewer (sonnet) 1, docs-writer (haiku) 1. No architect or tester, since
  the change is a mechanical attribute swap.
- **Lessons:**
  - For a mechanical swap, count the target occurrences in the file first, and put the real count in the issue
    rather than the estimate.
  - Do not rely on background sleep timers for waiting: wait on notifications, or poll the check runs.
- **Repeat check:** PR #322 (background sleep waits returned instantly).

### 2026-12-11: PR #324 (issue #313, with #306) Keep the UI culture set during startup

- **Cost and friction:** the architect (sonnet) could not confirm the root cause by reading the code. The coder
  (sonnet) found the mechanism: the culture set in the `async void` `OnStartup` chain is discarded when the
  dispatcher resumes. The fix sets an explicit process-wide culture. The first coder run was cut off by a usage
  limit mid-edit, and a second run resumed from the state in the worktree. No CI fix round. One review round
  (reviewer, sonnet) gave no blockers or majors and four minors, all recorded as no action: a stale test comment,
  a doc sentence about `Application.Current`, a test name, and an assertion that is skipped when no `Application`
  exists. The root cause was confirmed by behaviour: UI Automation ran in English on a German Windows, and the
  step counter now reads in English. The tester (sonnet) found through mutation checks that the dispatcher test
  still passed with only the text fix, and strengthened it. Role-agent runs: architect (sonnet) 1, csharp-coder
  (sonnet) 2, tester (sonnet) 1, reviewer (sonnet) 1 and docs-writer (haiku) 2, one of which wrote this entry.
- **Lessons:**
  - When the code does not settle a root cause, confirm it by observed behaviour before the fix is briefed, and
    add a regression test at the layer where the failure happens.
  - A regression test must fail when the fix is reverted; run the mutation check before the report.
  - Commit the worktree before a long coder run, so a usage-limit cut loses nothing.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291, #293, #316 and #320, so the
  lead decides under the Escalation rule. The commit-before-a-coder-run lesson repeats PR #281 and PR #291, so it
  goes to the lead under the Escalation rule. The mutation-check lesson repeats PR #238 and PR #280 (a test must
  reach the guard it names), so the lead should weigh it under the same rule. The stale comment and stale doc
  sentence were minors left as no action; they repeat PR #272, #278 and #291 (stale doc sentences after a
  change). The confirm-by-behaviour lesson is related to PR #257 (check a hypothesis against the evidence before
  fixing) and PR #246, but it is new.

### 2026-12-10: PR #322 (issue #309) Light theme secondary text legibility

- **Cost and friction:** no CI fix rounds and no denied actions. The issue's stated cause, a wrong resource, was
  wrong: WPF-UI's Secondary text brush already passes WCAG AA contrast on paper. The real problem was thin 12px
  text. The fix is a darker `Ng.Brush.TextSecondary` at 0.8 opacity, found by measuring the contrast ratio and the
  rendered pixels. One review round (reviewer, sonnet) gave no blockers or majors and two minors, both no action:
  icons still use `TextFillColorSecondaryBrush`, and `ui:Badge` Secondary is not text. `SchoolYearPage` was left
  out, because the parallel PR #315 edits it; it moves to follow-up #321. Sleep-based waits returned instantly in
  this harness and cost many wasted calls. About 4 role-agent runs: ui-designer (sonnet) 1, reviewer (sonnet) 1,
  docs-writer (haiku) 1, plus the orchestrator.
- **Lessons:**
  - Measure a contrast report on the rendered pixels as well as the resource value before choosing a fix; a value
    that passes on paper can still fail on thin text.
  - When a parallel open PR edits a page, move that page to a follow-up issue that names the PR it waits on.
  - In this harness, wait for agent notifications instead of counted sleeps.
- **Repeat check:** the measure-first lesson is close to PR #257 (check a UI hypothesis against the reported
  screenshots before fixing), so the lead should weigh it under the Escalation rule. The parallel-PR lesson is new.
  The wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255, #257, #262, #266, #269, #272 and #318;
  it is already a rule in `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-10: PR #323 (issue #303) Make startup order, Velopack hook and backup integrity check testable

- **Cost and friction:** the work was interrupted twice by the account usage limit. The architect run and then a
  tester run were cut off and resumed, with no work lost. The tester's first run created all tests before it was
  cut off, so a second tester run only verified and mutation-checked them. csharp-coder left two `LoggerMessage`
  methods in `App.xaml.cs` unused after an extraction. docs-writer found them, not the coder, and a follow-up agent
  run fixed them. Merging `origin/dev` conflicted once in `docs/workflow/test-audit.md` (F1 closed by PR #302, F2
  and F3 closed here), and the conflict was resolved by hand. Review was opus, one round, with no blockers or majors
  and four minors left as no action: the column placement of a test-audit table, the real `HostStartupSteps` tested
  only on a host-creation failure, a culture test without a real yield, and the doc comment of an optional
  constructor parameter. About 11 role-agent runs: architect (opus), reviewer (opus), csharp-coder and tester
  (sonnet), and docs-writer and the small coder fixes (haiku).
- **Lessons:**
  - Tell csharp-coder to remove members that an extraction leaves unused.
  - After a rate-limit cut-off, check the worktree before re-running a role.
  - Keep fixes to `docs/workflow/test-audit.md` rows in the same docs run as the code that closes them.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291, #293, #316 and #320, so the lead
  decides under the Escalation rule. The check-before-re-run lesson is close to PR #281 and PR #291 (commit the
  worktree before a long wait, so a cut-off loses nothing), so the lead should weigh it under the same rule. The
  unused-member lesson and the test-audit row lesson are new.

### 2026-12-10: PR #320 (issue #315) School year page: closed-on date no longer clipped by the lock icon

- **Cost and friction:** the first ui-designer run was cut off by a usage limit after one XAML edit, and it was
  re-run. Its first layout used `MinWidth` columns, which pushed the unlock button out of view at a 900 px window
  width, so it was replaced with a `WrapPanel`. No CI fix round. One review round (reviewer, sonnet) with no
  blockers or majors and one cosmetic minor: the row columns no longer line up between rows once the `WrapPanel`
  wraps. It is recorded as no action. The smoke start passed. Role-agent runs: ui-designer (sonnet) 2, one of them
  cut off, reviewer (sonnet) 1 and docs-writer (haiku) 1, which wrote this entry. The orchestrator spent many wait
  turns because background sleep waits returned instantly in the harness. The English wording and the light theme
  were not checked on a screenshot. In the English run the page showed German, which looks like a separate,
  pre-existing language-timing issue and not part of this change.
- **Lessons:**
  - Brief the ui-designer to check a row layout at the narrowest supported window width (900 px here), so that a
    control cannot be pushed out of view unnoticed.
  - When a fix accepts a cosmetic loss, such as column alignment, name it in the PR so review does not raise it as new.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291, #293 and #316, so the lead decides
  under the Escalation rule. The narrow-width lesson is new. The trade-off lesson is new. The wait lesson repeats PR
  #196, #219, #226, #233, #234, #238, #240, #255, #257, #262, #266, #269 and #272; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-10: PR #319 (issue #307) Keep the page parameter on back navigation

- **Cost and friction:** the first csharp-coder run was cut off by a usage limit and was re-run once. One review
  round found no blockers or majors, only minors: an unbounded navigation history, undocumented assumptions, missing
  tests for plain `Navigate`, the back button and a refused back, and a missing `AGENTS.md` note. The minors in
  scope were fixed in one more round, and a second review at the new SHA followed. The coder could have capped the
  history, and the tester could have covered those paths on the first run. Two cosmetic minors were left as no
  action. No CI fix round so far. The sandbox denied the tester a mutation check, and it was not retried. One full
  App test run failed once (1 failure, partial count) while a format run overlapped in the same worktree; two clean
  reruns passed (1286 tests). Role-agent runs: csharp-coder (sonnet) 3, one of them cut off, tester (sonnet) 1,
  docs-writer (haiku) 2 and reviewer (sonnet) 2. No architect.
- **Lessons:**
  - Brief the csharp-coder with every path a change touches (plain navigate, the back button, a refused back), and
    cap any history it keeps by design.
  - Do not run `dotnet format` and `dotnet test` at the same time in one worktree; run them one after the other.
  - Report a denied mutation check to the lead; do not retry it in another form.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291 and #293, so the lead decides
  under the Escalation rule. The missing-path lesson is close to PR #212 and PR #238 (a test must reach the guard it
  names), so the lead should weigh it under the same rule. The overlapping-run failure is related to PR #228 and
  PR #235 (parallel builds in one worktree), but it was a flaky test run, not a build artifact. The denied-check
  lesson repeats PR #262, PR #290 and PR #291 (report a denial, do not work around it), so it goes to the lead under
  the Escalation rule. The unbounded-history finding is new.

### 2026-12-10: PR #318 (issue #302) Remove unused AverageService

- **Cost and friction:** no CI fix rounds so far, no blocked steps and no denied actions. One review round gave no
  blockers or majors and no minors that needed action. The first csharp-coder run was cut off by a usage limit after
  it had formatted the code, and that code did not compile: `using NexGrades.Domain.Grading;` was missing from
  `VoidedGradeExclusionTests`. The second run fixed it. Orchestrator sleep-based waits returned instantly in this
  harness and cost many wasted tool calls. Role-agent runs: csharp-coder (sonnet) 2, reviewer (sonnet) 1 and
  docs-writer (haiku) 1. Tests: NexGrades.Tests 1044 and NexGrades.App.Tests 1275, all passing; the smoke start passed.
- **Lessons:**
  - A coder must build before it reports its edits done, and format only after the build passes.
  - A service with no production caller is found cheaply by grepping its DI registrations against its usages during
    a test audit.
  - In this harness, wait for agent notifications instead of counted sleeps.
- **Repeat check:** PR #305 (sleep-based waits), which is already a rule in `.claude/agents/issue-orchestrator.md`, so
  no new escalation. The build-before-report lesson is related to PR #252 (run the CI-equivalent build before the
  handback), but it is a different miss. The unused-service grep lesson is new.

### 2026-12-10: PR #317 (issue #310) Student page notes list readable in dark mode

- **Cost and friction:** one review round (reviewer, sonnet) with one cosmetic minor: the attributes of the renamed
  `ui:ListView` tag were not re-aligned. The ui-designer (haiku) fixed it, and the reviewer re-confirmed. The first
  ui-designer run (sonnet) was cut off by a usage limit, and a second run resumed from the edit already in the
  worktree. It confirmed the fix with a temporary probe test, which was deleted before the handback. No CI fix round.
  The smoke start passed at both commits. About 7 role-agent runs: ui-designer (sonnet) 2 and (haiku) 1, reviewer
  (sonnet) 2, docs-writer (haiku) 1. The fix swaps the plain `ListView` on the student page for `ui:ListView`, because
  WPF-UI gives only its own control an implicit style. A scan found no other plain `ListView`. Issue #309 has a
  different cause and stays open.
- **Lessons:**
  - When a tag is renamed, re-align its attributes in the same edit, and check the changed tag's layout before the
    handback.
  - When a fix swaps a control for its WPF-UI version, scan the XAML for other plain uses of that control and say what
    the scan found.
- **Repeat check:** the alignment lesson is new; the review minor was cosmetic, not a wrap-width miss like PR #229
  or PR #246. The scan lesson is related to PR #257 (WPF-UI's keyed style not applied to a grid's own row style),
  but it is a different control, so the lead should weigh it under the Escalation rule. The usage-limit cut-off
  repeats PR #219, #272, #278 and #281; the lead decides whether that counts under the Escalation rule.
>
### 2026-12-10: PR #316 (issue #304) Pin the one-enrollment-per-year rule and move grade tests

- **Cost and friction:** test-only change plus a docs clarification of the one-enrollment-per-year rule, which
  is now pinned by tests. The `RecordGradeAsync` tests moved into `GradeServiceTests`. The `PageNavigator` test
  files were left unmerged because each covers a different slice with its own nested fixtures. No follow-up issue
  was filed for them. Issue #312 is a separate enhancement, "Allow moving a student to another class within
  the same school year", not a follow-up of this PR. The tester run was cut off once by a usage limit and was
  re-run with one resume. No CI fix round. One review round (reviewer, sonnet) with no findings. No smoke start,
  because the change touches no App code. About 5 role-agent runs: tester (sonnet) twice, docs-writer (haiku)
  twice and reviewer (sonnet) once. No architect.
- **Lessons:**
  - When the docs clarify a rule, add the test that pins it in the same PR, so the sentence and the test change
    together.
- **Repeat check:** the usage-limit cut-off repeats PR #219, #272, #278, #281, #291 and #293 (a usage or rate limit
  cut off a run), so the lead decides under the Escalation rule. The docs-and-test lesson is related to PR #212
  and PR #238 (a test must reach the guard it names), but it is a different lesson.

### 2026-12-10: PR #305 (issue #274) Test audit

- **Cost and friction:** one review round with four minors, all fixed in scope. No CI fix round so far, no blocked
  steps and no denied actions. The tester's first audit doc claimed a docs/code disagreement about
  `ClassGroup.FoundedInSchoolYearId` that the code does not have. The resolver test seeded only one school year, and an
  overlap test had no control case. Test-only change: NexGrades.Tests 1015 -> 1046 tests, NexGrades.App.Tests 1262 ->
  1263; NexGrades.Tests coverage 97.79% -> 98.06%. NexGrades.Tests wall time fell from about 1.1 min to about 16-20 s
  by copying one migrated template database per process. About 11 role-agent runs: architect (opus) 1, reviewer (opus)
  and (sonnet) 1 each, tester (sonnet) 3, docs-writer (haiku) 3, and this entry. The orchestrator's sleep-based waits
  were unreliable in this harness.
- **Lessons:**
  - Before a doc or report says that code and docs disagree, read the code it names; the claim here was wrong.
  - Brief testers to add a control case to every overlap test, and a second seeded id to every resolver test.
  - Wait on long agent runs with a for-loop that sleeps for real and checks a deadline, not counted background sleeps.
- **Repeat check:** the control-case lesson is close to PR #280 (assert an expected row exists first, so the test
  proves the path runs) and PR #238 (a test must reach the guard it names); the lead should weigh it under the same
  rule. The seeding lesson is new. The disagreement lesson is close to PR #230 and PR #246 (check each docs claim
  against the code or behaviour it cites); the lead should weigh it under the Escalation rule. The wait lesson repeats
  PR #196, #219, #226, #233, #234, #238, #240, #255, #257 and #262; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-10: PR #301 (issue #299) Tests for AbandonedResetNotice and an exhaustive reason mapping

- **Cost and friction:** no CI fix round. One review round (reviewer, sonnet) found no blockers, majors or minors.
  Role-agent runs: csharp-coder (sonnet) 1 and tester (sonnet) 1 for the code and tests, reviewer (sonnet) 1 and
  docs-writer (haiku) 1. No architect. The tester left a background full-suite `dotnet test` running after it handed
  back. Its hung testhost locked the test project's bin folder and blocked the orchestrator's build until the lead
  stopped it; the permission classifier denied a process kill. After the process was gone the full suite passed with
  no hang (1015 + 1274 tests), so the hang was never traced to the new tests. Counted sleeps in the harness returned
  instantly, so the waits used date-checked loops.
- **Lessons:**
  - A role agent must not leave a background test run alive after it hands back; it checks the process list before
    it reports.
  - Give every long `dotnet test` run `--blame-hang --blame-hang-timeout 5m`, so a hung test host ends the run
    instead of locking the bin folder.
- **Repeat check:** the background-process lesson is close to PR #239 (an AppHost and its containers kept running for
  hours after the agent reported, and locked the build output), so the lead should weigh it under the Escalation rule.
  The `--blame-hang` lesson is new. The denied kill repeats the denial lessons of PR #262, PR #290 and PR #291 (report
  a denial, do not work around it). The wait lesson repeats PR #196 and later PRs; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-10: PR #300 (issue #176) Organize Domain services and tests by feature folder

- **Cost and friction:** no CI fix round, one review round (reviewer, sonnet): no findings. Pure move PR (81 renames,
  82 edited files), counts unchanged (1015 + 1262 tests), 0 warnings. Role-agent runs: architect (sonnet) 1,
  csharp-coder (sonnet) 1, tester (sonnet) 1, docs-writer (haiku) 2 and reviewer (sonnet) 1. The coder had to fix
  three partially qualified `Services.X` XML doc crefs (CS1574) and a XAML alias clash (`grades:`), which the
  architect's risk list had not predicted. In this harness, counted `sleep` rounds returned instantly, so waits on
  role agents were done with `ping -n` instead.
- **Lessons:**
  - For a move PR, the architect's file map plus a split of "source first, tests second" worked: the solution only
    builds once both are done, so the coder builds just the App project.
  - Check partially qualified crefs and XAML alias names when a namespace is split.
- **Repeat check:** none.

### 2026-12-09: PR #298 (issue #292) Abandoned database reset notice

- **Cost and friction:** no CI fix round. One review round (reviewer, sonnet) gave no blockers or majors and three
  minors. One minor is recorded as no action: hardening for an unobserved fire-and-forget call is not a realistic
  risk. The other two are filed as follow-up issue #299. Role-agent runs: csharp-coder (sonnet) 1, including its own
  tests, reviewer (sonnet) 1 and docs-writer (haiku) 3. No architect and no separate tester run. The first
  docs-writer pass missed `docs/domain/onboarding.md`, so a small extra docs run was needed. The orchestrator's wait
  loops returned instantly in this harness, so the waits made many calls that said nothing about elapsed time.
- **Lessons:**
  - Give docs-writer the list of every domain page a change touches, and have it search `docs/domain/` for the
    changed behaviour.
  - Wait for a long agent run on its completion notification, not on many short wait calls.
- **Repeat check:** the docs-miss lesson is close to PR #239 (have the docs step search the whole repository for
  statements the change makes false), so the lead should weigh it under the Escalation rule. The wait lesson repeats
  PR #196, #219, #226, #233, #234, #238, #240, #255, #257, #262 and #297; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation.

### 2026-12-09: PR #297 (issue #185) First-start onboarding

- **Cost and friction:** one review round (reviewer, opus) with no blockers or majors and three minors: a broad
  catch on a view-model read that did not follow the catch rule in `docs/domain/async-loads-in-view-models.md`,
  student name order built in code instead of a resource, and closing the window not recording `Dismissed`. Two
  minors were fixed in scope and the third is recorded as no action. The re-review at the new SHA was clean. No
  CI fix round. Role-agent runs: architect (opus) 1, csharp-coder (sonnet) 2, ui-designer (sonnet) 1, tester
  (sonnet) 1, docs-writer (haiku) 3 including this entry, and reviewer (opus) 2. The tester ran mutation checks.
  The smoke start passed twice. The orchestrator waited with long foreground sleeps; background sleeps returned
  instantly in this harness, so real waits needed a date-checked loop. The two review findings a role should have
  caught, the async-load catch rule and the name order from a resource, were both csharp-coder items.
- **Lessons:**
  - Name `docs/domain/async-loads-in-view-models.md` in the csharp-coder brief for every view-model load, so the
    catch follows its rule.
  - Put user-visible text such as name order in a resource, and name that resource in the brief.
  - When a window or dialog can close in more than one way, list each close path and check that each one records
    its outcome.
  - Wait on a deadline checked against `date`, never a count of sleep rounds.
- **Repeat check:** the async-load catch lesson repeats PR #207, PR #212, PR #278 and PR #290 (copy the existing
  catch pattern for view-model loads), so it goes to the lead under the Escalation rule. The name-order lesson is
  close to PR #272 (localize every visible string), so the lead should weigh it under the same rule. The wait
  lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255, #257 and #262; it is already a rule in
  `.claude/agents/issue-orchestrator.md`, so no new escalation. The close-path lesson is new.

### 2026-12-09: PR #295 (issue #294) Mention Reset database in README and tidy the retrospective

- **Cost and friction:** merge-ready, with one review round (reviewer, haiku) that gave "Ready to merge" at c66af4f,
  with no blocker and no major. The CI checks on the reviewed commit were still running when this entry was drafted.
  The one minor was out of scope: the "Nothing is ever deleted" invariant in `AGENTS.md` does not mention the reset
  exception, so it is filed as issue #296. The docs-writer had no shell tool, so it could not run `git diff --stat`,
  and the orchestrator ran it instead. Three role-agent runs: docs-writer (haiku) twice and reviewer (haiku) once.
  No CI fix round and no denied actions.
- **Lessons:**
  - Give docs-writer a shell tool, or have the orchestrator run `git diff` for it before the handback.
  - When a docs change touches an invariant, check the invariant's exceptions in `AGENTS.md` in the same change.
- **Repeat check:** the no-shell lesson repeats PR #266 and PR #281 (docs-writer cannot run Bash) and PR #290 (no
  shell for docs-writer), so it goes to the lead under the Escalation rule. The invariant lesson is close to PR #272
  and PR #278 (stale doc sentences after a change), so the lead should weigh it under the same rule.

### 2026-12-09: PR #293 (issue #268) Class grade bucket editing

- **Cost and friction:** about 12 role-agent runs: architect (opus) 1, csharp-coder (sonnet) 3, ui-designer
  (sonnet and haiku) 2, tester (sonnet) 1, reviewer (opus) 3 and docs-writer (sonnet and haiku) 2. The first
  csharp-coder run could not build, because the .NET 11 SDK was not on PATH; the lead supplied an environment
  prefix, and the coder's re-run generated the migration. The rate limit cut off the first review, which was
  re-run. The smoke start first read no log, because `DOTNET_ROOT` was missing in the PowerShell session; the prefix
  fixed it. One review round gave two in-scope minors, both fixed, and no CI fix round. The review found two misses
  that a role should have caught: a tooltip's local value overrode a style trigger setter (ui-designer), and an
  archived row showed an unsaved weight (csharp-coder).
- **Lessons:**
  - Put the .NET 11 environment (`PATH` and `DOTNET_ROOT`) in the same command as each build and smoke-start run.
  - Brief the ui-designer to check each local value set on a control, such as a tooltip, against the style's
    triggers.
  - Brief the csharp-coder that an archived row shows the stored weight, never an unsaved edit.
- **Repeat check:** the environment lesson repeats PR #260 (shell environment state does not persist between tool
  calls) and is related to PR #255 (say which command an environment prefix applies to), so it goes to the lead
  under the Escalation rule. The rate-limit cut-off repeats the usage-limit cut-offs in PR #219, #272, #278 and #281;
  the lead decides whether that counts under the Escalation rule. The local-value lesson is related to PR #257 (a
  grid's own row style replaced the keyed WPF-UI style), but it is a different miss. The archived-row finding is
  related to PR #272 (archived row showing unreadable weight text), but it is a different defect. The missing SDK on
  PATH repeats PR #287, PR #289 and PR #291 (no .NET SDK, or the .NET 11 SDK not on PATH), and PR #290 (an SDK 10
  where `global.json` pins 11.0). It goes to the lead under the Escalation rule.

### 2026-12-09: PR #291 (issue #186) Settings: Reset database

- **Cost and friction:** one review round (reviewer, opus) with a major: a locked database file kept the reset
  marker, so the next start could delete data written after the backup. The fix abandons the reset when the file is
  still in use at that start, then one re-review. Two minors were fixed in one more round, then a small re-review.
  No CI fix round so far. The first csharp-coder could not build, because the .NET 11 SDK was not on PATH (a
  per-user install needs `DOTNET_ROOT` and `PATH`). A rate-limit interruption cut one coder agent off, and it was
  re-run. The permission classifier denied a tester's mutation-check command, and it was not worked around.
  Review findings a role should have caught: the architect and the csharp-coder should have found the locked-file
  path, because the app has no single-instance check. The csharp-coder reused one abandon log message for a
  different reason and left stale XML docs after a behaviour change. Role-agent runs by model: architect (opus);
  reviewer (opus) twice and (sonnet) once; csharp-coder (sonnet) four times; ui-designer (sonnet) once; tester
  (sonnet) twice; docs-writer (sonnet) twice and (haiku) twice. Follow-up: #292.
- **Lessons:**
  - Put the SDK prefix (`DOTNET_ROOT` and `PATH`) in every build brief, so no run stops on a missing SDK.
  - Have the architect list every path that deletes or replaces data, and each assumption it relies on (here,
    that no second instance holds the file), before code is written.
  - Give each distinct failure cause its own log message, and update the XML doc comments in the same change as
    the behaviour.
  - Brief a tester with a command form the permission classifier allows, and report a denied command rather than
    working around it.
  - Commit the worktree before a long coder run, so a usage-limit cut loses nothing.
- **Repeat check:** the SDK-prefix lesson repeats PR #289, so it goes to the lead under the
  Escalation rule. The denied-command lesson repeats PR #262 (a git command denied by the classifier), and the
  commit-before-wait lesson repeats PR #281; both go to the lead too. The stale-docs lesson repeats PR #272 and
  PR #278 (stale doc sentences after a change), so it goes to the lead under the Escalation rule. The
  single-instance review finding and the shared log message are new.

### 2026-12-09: PR #290 (issue #188) Let the user edit a student's joined date

- **Cost and friction:** the first run was blocked, because the dev machine had only the .NET SDK 10 and
  `global.json` pins the 11.0 band. The lead installed 11.0.101, and the run resumed. Role-agent runs: csharp-coder
  (sonnet) 3, ui-designer (sonnet) 1, tester (sonnet) 1, docs-writer (haiku) 2 including this entry, and reviewer
  (sonnet) 2. One review round gave no blockers or majors and two in-scope minors, both fixed in one fix round: a
  reload catch filter that did not follow the existing reload pattern, and a dirty check that compared a date-only
  value as a `DateTime`. Both are things the coder should have caught from the existing `ReloadSubjectsAsync`
  pattern. The tester's mutation checks on App production files were denied by the permission system, and they were
  not worked around. The docs-writer had no shell, so it left a few lines over 120 characters, which no check
  enforces. No CI fix round; CI was still pending when this entry was written.
- **Lessons:**
  - Check the local SDK against `global.json` before the first run; a mismatch blocks every role.
  - Brief csharp-coder to copy the catch and the reload pattern of the existing view-model loads, and to compare
    date-only values as dates.
  - When a permission denial blocks a mutation check, report it to the lead; do not work around it.
  - Give docs-writer the 120-character limit, and have the lead or orchestrator check changed line lengths, because
    docs-writer has no shell.
- **Repeat check:** the reload-pattern lesson repeats PR #207 (copy the existing catch pattern for view-model loads)
  and PR #212 (every async load needs a catch-and-log), so it goes to the lead under the Escalation rule. The
  line-limit lesson repeats PR #229, PR #246 and PR #250 (docs-writer and the wrap width), and the no-shell lesson
  repeats PR #266 and PR #281 (docs-writer cannot run Bash), so both go to the lead under the Escalation rule. The
  SDK check and the date-compare lesson are new. The denied-check lesson is related to PR #219 and PR #262
  (permission denials), but it is a different lesson.

### 2026-12-09: PR #289 (issue #189) Scoped ui:Button template override for PressedForeground binding errors

- **Cost and friction:** the first attempt stopped because the .NET 11 SDK was not on PATH (a per-user install needs
  `DOTNET_ROOT` and `PATH` set). It resumed after the lead supplied them. The ui-designer's first template copy
  contained hex colours, which broke the existing `XamlSources_HaveNoHexColours` design-rule test. One extra
  ui-designer round fixed the colours. The new test had a missing `using` and no `Application` instance, and the tester
  fixed it. The ui-designer should have run the full test suite after adding the XAML. The reviewer (sonnet) gave
  "Ready to merge" with no blockers or majors and three minors: the `Anchor` premise was not verified (checked against
  upstream WPF-UI and confirmed), the test depth, and a duplicated test helper. The last two are recorded as no action.
  Role-agent runs: 5 (ui-designer twice, tester and reviewer on sonnet, docs-writer on haiku). No CI fix round and one
  review round. Follow-up #288 removes the template copy once WPF-UI fixes the binding.
- **Lessons:**
  - Put the SDK prefix (`DOTNET_ROOT` and `PATH`) in every build brief, so no run stops on a missing SDK.
  - A ui-designer must use theme resources, not hex colours, and run the full `dotnet test` after adding XAML.
  - Check a framework premise (here the `Anchor` name) against the upstream source before it goes into code or a brief.
- **Repeat check:** the premise lesson repeats PR #246 (check external behaviour before writing it) and PR #279 (check
  the framework behaviour a brief relies on), so it goes to the lead under the Escalation rule. The SDK prefix is
  related to PR #255 and PR #260 (environment prefixes and shell state), but the cause here is a missing SDK on PATH,
  so it is a different lesson. The hex-colour and full-test lessons are new.

### 2026-12-09: PR #287 (issue #136) Opt-in Azure Trusted Signing

- **Cost and friction:** no CI fix round. One review round (reviewer, sonnet) found one major and three minors. The
  major was a wrong JSON key: `CodeSigningAccountName` where the Azure Trusted Signing setting is
  `TrustedSignAccountName`. The csharp-coder should have verified the key, but no .NET SDK or web access was on the
  machine to check it. The three minors were in scope and were fixed, and the re-review gave "Ready to merge".
  Only a PowerShell parse check ran locally, because the .NET SDK is missing there. Role-agent runs: csharp-coder
  (sonnet) 2, docs-writer (haiku) 2 and reviewer (sonnet) 2. No architect, ui-designer or tester run. No smoke start,
  because the change touches no App code. Background agents were slow.
- **Lessons:**
  - Verify each external configuration key (here the Azure Trusted Signing JSON key) against the tool's documentation
    or source before the coder writes it. If neither is reachable locally, the brief says the key is unverified and
    the reviewer checks it.
  - When the .NET SDK is missing locally, the PR says which checks did not run; CI is then the build check.
- **Repeat check:** the external-behaviour lesson repeats PR #246 (check the behaviour a brief assumes against the
  real tool before writing it), so it goes to the lead under the Escalation rule. The local-SDK lesson is new.

### 2026-11-29: PR #284 (issue #283) Suppress CA1031 with an attribute instead of a pragma

- **Cost and friction:** none blocking. No CI fix round. One review round (reviewer, sonnet) gave "Ready to merge"
  with no findings. Role-agent runs: csharp-coder (sonnet) 1, reviewer (sonnet) 1 and docs-writer (haiku) 1, which
  wrote this entry. No architect, ui-designer or tester run, because the change has no behaviour change and existing
  tests already cover it. The smoke start passed at the committed SHA. Background sleeps returned instantly, so the
  orchestrator waited on file changes instead.
- **Lessons:**
  - For a mechanical analyzer suppression fix with no behaviour change, skip the architect and the tester.
  - Wait on file changes or a date-checked deadline, never on counted sleep rounds.
- **Repeat check:** the mechanical-fix lesson repeats PR #217 (skip architect and tester for a mechanical analyzer
  fix), so it goes to the lead under the Escalation rule. The wait lesson repeats PR #196, #219, #226, #233, #234,
  #238, #240, #255, #257, #262, #266, #269 and #272; it is already a rule in `.claude/agents/issue-orchestrator.md`,
  so no new escalation.

### 2026-11-29: PR #281 (issues #271, #183) Bulk-assign a subject to classes

- **Cost and friction:** The 5-hour usage limit cut the run off once, in the middle of the tester run; the work
  resumed from the uncommitted worktree after the reset (a half-written test check found nothing broken, and the
  tester finished the mutation checks). Role runs were slow: coder, ui-designer, tester and docs-writer (haiku) each
  ran several minutes, and the orchestrator waited with many polling loops. No CI fix rounds. One review round gave
  no blockers or majors and two minors, one of them "no action". The lead sent the PR back after "Ready to merge": the
  other minor (the offer throwing after a successful create left the form open with an unset edit id) is in code this
  PR adds, so under the minors rule it is an in-scope minor and was fixed in this PR (try/catch/finally so the page
  always leaves; test with a throwing offer) instead of becoming follow-up #282 (which is now closed by this PR); one
  extra round of coder, tester, delta review, smoke start and CI. The docs-writer reported that Bash was unavailable
  to it, so it could not run `git diff`. Agents ran in sequence in one worktree (architect, csharp-coder, ui-designer,
  tester, docs-writer, reviewer), on sonnet, with haiku for the docs.
- **Lessons:**
  - Commit the worktree before a long wait, so a usage-limit cut loses nothing.
  - Keep test and docs runs short and well scoped.
  - When a follow-up dialog is added after a save, check the unexpected-exception path after a successful create
    (the form kept an unset edit id).
  - An orchestrator must fix a minor that sits in code the PR itself adds, and file follow-ups only for code
    outside the PR.
- **Repeat check:** none.

### 2026-11-29: PR #280 (issue #275) Rollover: add the default bucket template for a subject without templates

- **Cost and friction:** one review round with a major: the audit tests ran without `ClosedYearAuditInterceptor`,
  so their "no audit entry" assertions were vacuous. The tester fixed it, and the re-review was clean. The tester
  should have attached the interceptor for a "no audit entry" assertion and added the rollback test. The coder hit
  analyzer MA0051 (method too long) and extracted a helper. Role-agent runs: csharp-coder (opus) 1, tester (sonnet)
  2, docs-writer (haiku) 2 and reviewer (opus) 2. No denied actions. No CI fix round, because CI had not been seen
  when this entry was written. The smoke start passed at e2ce77d; the later commit changed tests only.
- **Lessons:**
  - When a test asserts that nothing was audited, first assert that an expected audit row exists, so the
    interceptor is proven to run.
  - Brief the tester to attach the real interceptor, and to add a rollback test for any multi-write operation.
  - Check method length (MA0051, 60 lines) before handing back a C# change.
- **Repeat check:** the MA0051 finding repeats PR #235, so it goes to the lead under the Escalation rule. The
  audit-proof lesson is related to PR #212 and PR #238 (a test must reach the guard it names), but it is a different
  lesson. The rollback-test lesson is new.

### 2026-11-29: PR #279 (issues #187, #192) Reset settings and a Restart now button for the language

- **Cost and friction:** about 9 role-agent runs: architect, csharp-coder twice, ui-designer, tester, docs-writer
  twice (once for this entry) and reviewer twice. Sonnet did the code, the tests and the review; docs-writer ran on
  haiku. One placeholder agent run, started by the orchestrator, was wasted. No CI fix round. The first review gave
  no blockers or majors and two in-scope minors. The restart launch caught only two exception types, although the
  docs say it never throws. The failure log written after the host is disposed is best-effort. Both were fixed, and
  the re-review was clean. The architect's plan and the csharp-coder needed no rework. The tester's mutation checks
  on five guards all caught their change. The tester found that `PageNavigator` swallows a throwing leave check,
  while the brief had assumed the exception propagates. Background sleeps returned early in this harness, so the
  orchestrator's waits were slow.
- **Lessons:**
  - When the docs say a path never throws, catch what the docs promise, or name in the docs the exceptions it
    covers, and brief the coder on that contract.
  - Check each framework behaviour that a brief relies on (here, whether a throwing leave check propagates) against
    the code before the brief goes out.
  - Say in the docs when a log write is best-effort, such as one made after the host is disposed.
  - Do not start a role agent without a brief; a placeholder run costs as much as a real one.
- **Repeat check:** the narrow-catch lesson repeats PR #207 (a catch narrower than the contract of the path), so it
  goes to the lead under the Escalation rule. The assumed-behaviour lesson repeats PR #246 (check the behaviour an
  issue or brief assumes before writing it), so it goes to the lead too. The placeholder run repeats the wasted agent
  call of PR #202, so it goes to the lead too. The wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240,
  #255, #257, #262, #266, #269 and #272; it is already a rule in `.claude/agents/issue-orchestrator.md`, so no new
  escalation. The best-effort log lesson is new.

### 2026-11-29: PR #278 (issue #270) Assign subjects to a class, part 1 of #183

- **Cost and friction:** the 5-hour usage limit cut off the first tester run, and the pipeline hit the limit once.
  The next tester run resumed from the partial files. Role-agent runs: architect (opus) 1, csharp-coder (opus,
  then sonnet twice, for the logging and review fixes) 3, ui-designer (sonnet) 1, tester (sonnet) 2, docs-writer
  (haiku) 3 including this entry, and reviewer (opus full pass, then sonnet delta pass) 2. The coder first left out
  view-model failed-read logging, and the orchestrator caught it before review. The opus review found no blockers or
  majors and four minors, all in scope and fixed: a view-model load caught a fixed exception list instead of
  `Exception`, although the pattern in `docs/domain/async-loads-in-view-models.md` (on `dev`) was not followed; a
  read-only hint flashed while subjects loaded, because the view model had no loaded flag; and two stale doc
  sentences, one describing phased checks as list order and one saying "disabled" where the control is hidden. The
  tester's mutation check covered 8 guards. No CI fix round. The smoke start passed at both commits.
- **Lessons:**
  - Name `docs/domain/async-loads-in-view-models.md` in the csharp-coder brief for every view-model load, so the
    catch, the loaded flag and the failed-read log follow it.
  - Brief the csharp-coder to add a loaded flag wherever a view shows a hint before its first load finishes.
  - Have docs-writer check each sentence about ordering and control state (disabled, hidden) against the code
    before it hands back.
- **Repeat check:** the catch and failed-read logging lesson repeats PR #207 (copy the existing catch pattern for
  view-model loads) and PR #212 (every async load needs a catch-and-log), so it goes to the lead under the
  Escalation rule. The loaded-flag lesson is close to PR #235 (a state shown before the first load); the lead should
  weigh it under the same rule. The docs-matches-code lesson repeats PR #226, PR #230 and PR #263, so it goes to the
  lead under the Escalation rule.

### 2026-11-29: PR #276 (issue #273) Handle load and save failures on the subject page

- **Cost and friction:** 7 role-agent runs plus 1 re-review (csharp-coder sonnet twice, tester sonnet twice,
  docs-writer haiku once, reviewer sonnet twice; no architect or ui-designer). One review round gave no blockers
  or majors. The in-scope minors were a comment that described a duplicate-name rule that does not exist, and a
  log level of Warning where the docs say Error when the teacher sees an error. They were fixed with one coder and
  one tester pass, then a delta re-review. The tester's first mutation check made the host crash, because an
  in-flight test did not await its held load; the tester fixed it. No CI fix round. The harness completed counted
  sleeps instantly, so waiting was done with date-checked loops and the agent notifications. Out-of-scope or
  untested low-risk gaps (a superseded not-found run, a cancelled run that stays quiet, `_loadFailed` reset on
  re-navigation) are listed as no action in the PR.
- **Lessons:**
  - When briefing a coder on a view-model load catch, state the log level rule from
    `docs/domain/async-loads-in-view-models.md` (Error when the teacher sees an error), so the reviewer does not
    have to find it.
  - Brief the coder not to invent business-rule examples in comments; check them against the docs.
  - A tester's mutation check should await held loads in a `finally`, so a failing test cannot crash the host.
- **Repeat check:** none new; superseded-load tests were briefed this time (PR #272 lesson applied).

### 2026-11-28: PR #272 (issue #267) Edit a subject's grade bucket templates on the subject page

- **Cost and friction:** 16 role-agent runs (architect opus; csharp-coder opus once and sonnet twice; ui-designer
  sonnet three times; tester sonnet four times; docs-writer haiku twice; reviewer opus three times). The first tester
  run and the work in flight were cut off by the 5-hour usage limit and had to be restarted by the lead's resume
  message. The second tester run found the view-model tests had barely been written, so the first run's partial work
  was wasted. Two reviewer rounds: the first (Ready to merge) still had six in-scope minors (archive allowed with an
  invalid name, thousands separator accepted in weight text, archived weight truncated, hard-coded percent signs,
  identical automation names on every row, no superseded-load test), and the second three smaller ones (header column
  alignment after the label was removed, archived row showing unreadable weight text, stale doc sentence). Each
  needed a coder or designer, tester and re-review pass. A tester mutation script round-tripped files with PowerShell
  5.1 `Get-Content -Raw` and damaged non-ASCII characters. The tester noticed and repaired them, and later runs used
  byte copies (`cp`, `cmp`). Sleep-based waiting for long agent runs was noisy: the harness completed counted sleeps
  instantly and flooded notifications. No CI fix round (CI result is recorded in the PR).
- **Lessons:**
  - Brief the ui-designer on accessibility (per-row automation names) and on localizing every visible string,
    including units such as percent signs, so the reviewer does not find them.
  - Ask the tester for a superseded-load test whenever a view model gets a version guard.
  - When a label or column is removed, check the header and row widths.
  - Tell testers to use `cp` and `cmp` for mutation checks, never `Get-Content -Raw` round-trips in PowerShell 5.1.
  - For long agent runs, wait with one date-checked until-loop with a long deadline instead of many short sleeps.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255, #257, #262, #266 and
  #269; it is already a rule in `.claude/agents/issue-orchestrator.md`, so no new escalation. The version-guard test
  lesson repeats PR #212 and PR #238 (test the version guard in isolation, with a superseded load), so it goes to the
  lead under the Escalation rule. The other lessons are new.

### 2026-11-28: PR #269 (issue #227) Class page follows the year-lock convention

- **Cost and friction:** none blocking. No retries, no blocked agents, no CI fix round and no denied actions. One
  review round (reviewer, sonnet) gave no blockers or majors and two minors, both with no action: the load-failure
  path matches the existing pattern in `StudentViewModel`, and one test assertion is loose. Nothing in the review
  was a finding a role should have caught. The coder added the superseded-load guard without being asked, because
  the docs described it. Six role-agent runs: architect, csharp-coder, ui-designer, tester (sonnet), docs-writer
  (haiku, twice) and reviewer (sonnet). The tester's mutation checks found no gaps.
- **Lessons:**
  - When docs describe a load guard, the coder applies it without a brief; keep such patterns in the docs.
  - Name each assertion that must be exact in the tester brief; a loose assertion was the only test minor.
  - Give every wait a deadline checked against `date`, never a count of sleep rounds; sleep rounds returned
    instantly in this harness.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255, #257 and #262. It is
  already a rule in `.claude/agents/issue-orchestrator.md`, so no new escalation. The docs-guard lesson is related
  to PR #212 and PR #238 (load guards and their tests), but it is not the same lesson. The loose-assertion lesson
  is new.

### 2026-11-28: PR #266 (issue #261) Wording clarifications in agent and skill files

- **Cost and friction:** no CI fix rounds. Two reviewer passes (sonnet): two in-scope minors, both fixed:
  a parenthetical that was slightly inaccurate, and "the writer" where the rest of `docs-writer.md` says "you". The
  second pass was clean. Three role-agent runs: docs-writer (haiku) three times, and reviewer (sonnet) twice. No
  architect, csharp-coder or tester run. The change is docs-only and adds no new rules, so the smoke start does not
  apply. docs-writer has no Bash tool, so it cannot diff its own edits; background sleeps in the harness returned
  instantly, so the waits used date-checked loops.
- **Lessons:**
  - After a docs-writer edit, re-read the changed paragraph for parentheticals that overstate the rule and for
    person ("you" or "the writer") consistency with the rest of the file.
  - Let the orchestrator or lead check a docs-writer edit with a diff, because the docs-writer cannot run one.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255, #257 and #262. It is
  already a rule in `.claude/agents/issue-orchestrator.md`, so no new escalation. The person-consistency and
  parenthetical lessons are new.

### 2026-11-28: PR #265 (issue #241) Align the German final grade override no-proposal tooltip

- **Cost and friction:** none blocking. No retries and no CI fix round. One review round (reviewer, haiku) gave
  "Ready to merge" with no blockers or majors. Its one minor was that no test pins the German no-proposal tooltip
  text; it is recorded as no action, because the change is a single resource value. The smoke start passed. Three
  role-agent runs, all on haiku: csharp-coder, reviewer and docs-writer. No architect, tester or ui-designer run,
  because the change is one value in `GradesStrings.de.resx`.
- **Lessons:**
  - When a resource string changes, name in the brief whether a test pins it, or say why none does.
- **Repeat check:** the lesson repeats PR #240 (name each changed resource string that needs a test, or say why none
  is pinned), so it goes to the lead under the Escalation rule.

### 2026-11-28: PR #264 (issue #242) Harden superseded-load tests in the Classes overview

- **Cost and friction:** none. No CI fix round and no denied actions. One review round (reviewer, sonnet) gave no
  blockers or majors and three minors, all listed as no action. No review finding was one the tester should have
  caught. The tester noted that the production catch logs a superseded failure unconditionally, so a test cannot
  assert that no log line is written; the new test asserts `HasLoaded` and the list instead. Three role-agent runs:
  tester (sonnet), reviewer (sonnet) and docs-writer (haiku). No architect, csharp-coder or ui-designer run. The
  smoke start does not apply, because the change is test-only.
- **Lessons:**
  - When production code logs a path unconditionally, assert the observable state (here `HasLoaded` and the list)
    instead of the absence of a log line.
  - Run the mutation check before the report: inverting the version check must fail the new test. The tester did this.
- **Repeat check:** the mutation-check lesson of PR #238 was followed here, so it is not repeated. The log-assertion
  lesson is new.

### 2026-11-28: PR #263 (issues #258, #253) Docs minors: grade sheet cell selection and unguarded YearLock.ShowAsync

- **Cost and friction:** no CI fix rounds. Two haiku review passes, neither with blockers or majors. Pass 1 found three
  in-scope wording minors (the Ng.DataGrid table row should mention the grade sheet's Cell selection, the `ShowAsync`
  "shared state" mechanism was imprecise, the transient-view-model premise was unstated), fixed in one docs-writer run.
  The docs-writer's first wording of the `ShowAsync` mechanism was inexact and should have been checked against
  `YearLockViewModel` and `SchoolYearLockMonitor`. Pass 2 found two minors recorded as no action: the Ng.DataGrid row
  still says "Read-only" although the grade sheet sets `IsReadOnly` false (pre-existing wording, the page text already
  says the sheet is editable), and "once" in the `OnNavigatedToAsync` clause rests on the framework's call pattern.
  About 5 agent runs, all haiku.
- **Lessons:**
  - When documenting why an unguarded await is safe, have the docs-writer check the mechanism in the code, not only
    the call site.
  - An exemption clause should state the premise it depends on.
- **Repeat check:** none.

### 2026-11-28: PR #262 (issue #184) Warn on Add student when no active class exists

- **Cost and friction:** one fix round from the lead, and no CI fix round and no retries. The lead sent the PR back
  for its primary button wording. The first version used a new "Create class" text; the owner chose to reuse the
  existing "Add class" key `Classes_Overview_Add` instead. That cost one more csharp-coder run and a reviewer pass.
  Both review passes had no blockers or majors. The minors recorded as no action were: a cancellation while the dialog
  is open propagates, but the `AsyncRelayCommand` absorbs it; and the view-model test for the planned year repeats the
  Domain test. The send-back was about wording, not behaviour. One tester shell command (`git checkout -p`) was denied
  by the permission classifier, with no impact. Eight role-agent runs: architect, csharp-coder (twice), tester,
  docs-writer (sonnet and haiku), and reviewer (twice). No ui-designer run, because the change has no XAML. Waiting in
  this harness was noisy: many sleep rounds returned instantly.
- **Lessons:**
  - Give every wait a deadline checked against `date`, never a count of sleep rounds.
  - Keep interactive git commands such as `git checkout -p` out of role briefs; the permission classifier denied one.
  - When a new UI text names an action that an existing text already names, propose reusing that key.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238, #240, #255 and #257. It is already
  a rule in `.claude/agents/issue-orchestrator.md`, so no new escalation. The interactive-git lesson is new. The
  key-reuse lesson is related to PR #233 (a brief's key reuse checked against the key-naming rule), but it is a
  different lesson.

### 2026-11-28: PR #260 (issues #259, #256, #251) Orchestrator minors rule, exact CI wording, docs-writer wrap check

- **Cost and friction:** docs-writer (haiku) needed three passes on the orchestrator file. The first pass left step 11
  and step 13 inconsistent about where follow-ups are linked. A later pass left a short wrapped line and did not cover
  all the in-scope minors. Two reviewer rounds, sonnet then haiku, had no blockers or majors; the second round gave six
  more minors, filed as #261. Three docs-writer runs plus the retrospective run, and two reviewer runs; no code roles
  and no smoke start.
- **Lessons:**
  - When a rule is added in one step of the orchestrator file, grep the other steps and the final report line for the
    same rule in the same pass.
  - When a rule covers review findings, name which findings are in scope and which are filed as out of scope.
  - Shell environment state does not persist between tool calls, so put an exported variable and the commands that use
    it in one call (tracked in #261).
- **Repeat check:** the minors-without-follow-up lesson repeats PR #250 (two minors left as they were) and PR #255
  (minors left without a follow-up, filed by the lead as #256), so it goes to the lead under the Escalation rule; this
  PR is the fix. The rule-in-one-step lesson is related to PR #211 (a new rule checked against the later steps), but it
  is not the same lesson. The short-wrapped-line miss repeats PR #229 and PR #246. The shell-state lesson is new.

### 2026-11-25: PR #257 (issues #179, #180, #181, #182) Selected DataGrid rows readable in dark mode

- **Cost and friction:** one fix round. The first diagnosis said only the selected state was wrong, and it was not
  checked against the reported screenshots or the WPF-UI source. The screenshots show a white row that is not
  selected (#182), so the selection hypothesis could not explain them. The WPF-UI source is public on GitHub, but the
  package ships only compiled BAML, so the template was not read at first. The real cause was that `Ng.DataGridRow`
  replaced WPF-UI's row style: a `RowStyle` on the grid replaces the keyed `DefaultDataGridRowStyle`. The first round
  ran architect, ui-designer, reviewer (sonnet) and docs-writer (haiku), with no tester, because `XamlLoadTests` and
  `DesignSystemRulesTests` already cover the shared styles. The fix round cost one extra orchestrator round, with
  ui-designer, tester, docs-writer and reviewer runs (sonnet/haiku). It added the guard test
  `NgDataGridRowStyle_IsBasedOn_WpfUiDefaultDataGridRowStyle`. Orchestrator waits were slow because counted sleeps
  returned instantly in the harness. A manual visual check in dark mode is still needed, because the App cannot run
  headless.
- **Lessons:**
  - Check a UI hypothesis against the reported screenshots before fixing, and read the library source on GitHub when
    the package ships only BAML.
  - Give every wait a deadline checked against `date`, never a count of sleep rounds.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238 and #240. It is already a rule in
  `.claude/agents/issue-orchestrator.md` (date-checked waits), so no new escalation. The screenshot-and-source lesson
  is new.

### 2026-11-25: PR #255 (issue #254) Role and orchestrator build checks use the CI-equivalent build

- **Cost and friction:** none blocking: no CI fix round, no retries and no blocked agent. One review round (sonnet)
  gave no blockers or majors and two minors. The lead filed them as follow-up issue #256, because the orchestrator had
  left them without one, against the minors-to-follow-up rule: one is that the "same as verify-and-merge item 5"
  wording is slightly stricter than that item, the other is that the Git Bash `CI=true` prefix applies only to
  the build. Sleep-based waits returned instantly in the harness, so the wait for CI used a loop checked against
  `date`. Three role-agent runs: docs-writer (haiku) twice and reviewer (sonnet) once. No architect, csharp-coder,
  ui-designer, tester or smoke start: the change is docs-only, in three `.claude/agents` files.
- **Lessons:**
  - Give every wait a deadline checked against `date`, never a count of sleep rounds.
  - Say which command an environment prefix such as `CI=true` applies to, and where the shell changes that.
  - Make a "same as" cross-reference quote the referenced rule exactly, or say where it differs.
- **Repeat check:** the wait lesson repeats PR #196, #219, #226, #233, #234, #238 and #240. It is already a rule in
  `.claude/agents/issue-orchestrator.md` (date-checked waits, escalated earlier), and this run followed it, so no new
  escalation. The prefix lesson is new. The cross-reference lesson is related to PR #230 (a docs rule stricter than
  the code it cites), but it is about wording, not behaviour. The CI-build check is what PR #252 and PR #235
  asked for; this PR writes it into the agent files, so it is not counted as a repeat.

### 2026-11-25: PR #252 (issue #231) Async load doc and test

- **Cost and friction:** the orchestrator's first `git worktree add` call left out the path argument, so it
  created a stray worktree. The stray worktree was removed and the call redone. The removal left an empty `origin`
  folder in the main checkout; the lead found and removed it during verification. The tester (sonnet) and docs-writer
  (haiku) ran in parallel on docs-only and test-only files. The tester's mutation check on the new assertion
  failed as expected and was reverted before the tests were reported as done. The first push failed CI with CA1861
  (an inline array in the new test). The local build had been run without `CI=true`, so the warning did not fail
  it, and the orchestrator read the `1 Fehler` line in the tail of the output as noise. The tester moved the array
  into a static readonly field in one CI fix round, and a second review round at the new SHA gave "Ready to merge"
  again. The first review round (reviewer, sonnet) had also given "Ready to merge" with three minors; one of them was
  filed as a follow-up issue about the `YearLock.ShowAsync` wording. Seven role-agent runs in total: five before this
  entry (docs-writer haiku once, tester sonnet twice, reviewer sonnet twice), and two haiku runs for this entry and
  its correction. No denied actions. Docs and test only, no App production change, so no smoke start.
- **Lessons:**
  - Give `git worktree add` its path explicitly and check `git worktree list` before the next step; after removing a
    stray worktree, check the main checkout for a leftover folder.
  - Before the first push, run the CI-equivalent build and read all of its output, not only the tail:
    `CI=true dotnet build NexGrades.slnx -warnaserror --no-incremental`, from `src/NexGrades/`.
- **Repeat check:** the CI-build lesson repeats PR #235 (an incremental build hid MA0051 before the handback), so it
  goes to the lead under the Escalation rule. The worktree-path lesson is new. The parallel-build repeat of PR #228
  and PR #235 does not apply: the build error was CA1861, not a concurrent-build artifact. The `YearLock.ShowAsync`
  follow-up may be the same wording minor as in PR #230; the lead should confirm. The mutation check was run before
  the report, as the PR #238 lesson asks, so it is not repeated here.

### 2026-11-25: PR #250 (issue #247) Line-wrap rule for the docs-writer role

- **Cost and friction:** no retries, no CI fix rounds, no blocked steps. One review round (reviewer, sonnet) gave two
  minors (the "about 120" versus "paragraph width" wording; a vague line-length check) and "Ready to merge" at
  a6e9af8; both minors left as is. docs-writer (haiku) made the edit and applied its own new rule. Three role-agent
  runs (docs-writer haiku twice, reviewer sonnet once); no architect, coder, ui-designer or tester. Open decision for
  the owner: whether the brief template in `.claude/skills/implement-issue/SKILL.md` should mention the wrap rule.
  Several orchestrator background sleeps returned instantly, so waits relied on notifications.
- **Lessons:**
  - The wrap rule now lives in `docs-writer.md`; watch whether the extra re-wrap round disappears.
- **Repeat check:** PR #246 and PR #229 (docs-writer left lines over the wrap width); this PR is the fix.

### 2026-11-25: PR #249 (issue #248) Let the lead invoke implement-issue and verify-and-merge

- **Cost and friction:** the lead could not start `implement-issue` for #247, because the skill's
  `disable-model-invocation: true` refused the Skill tool, and the lead had to ask the owner to type the
  command. The owner wanted the lead to call the skill itself. The same flag was on `verify-and-merge`.
  The lead made the two-line change directly, without an orchestrator; one review round (reviewer, sonnet);
  docs-writer (haiku) wrote this entry.
- **Lessons:**
  - Check a skill's front matter for `disable-model-invocation` before planning to call it, and ask the owner
    early if it blocks the plan.
- **Repeat check:** none.

### 2026-11-25: PR #246 (issue #244) Aspire comment and docs minors from the #239 review

- **Cost and friction:** no retries, no CI fix round and no blocked steps. One review round (reviewer, sonnet)
  gave no findings and "Ready to merge" at 41ae703. The docs-writer (sonnet) left two lines over the wrap width
  (a CONTRIBUTING.md bullet and a sentence in this file); the orchestrator caught them in the diff, and a
  docs-writer (haiku) re-wrapped them. Role-agent runs: four after the PR was opened (docs-writer sonnet once,
  docs-writer haiku twice, reviewer sonnet once) and four before it. No architect, csharp-coder, ui-designer
  or tester ran. Several orchestrator background sleeps returned instantly, so the waits relied on agent
  notifications.
- **Lessons:**
  - Give docs-writer the exact wrap width up front and check each changed line's length before handing back.
  - Check a wording an issue suggests against the tool's real behaviour before writing it, and drop it if it
    does not apply (here the nuget-minor-patch group never reaches the three ignored packages).
  - Judge waits by `date` and check-run times, not by the number of sleep rounds.
- **Repeat check:** the wrap-width lesson repeats PR #229 (the docs brief needs the line limit), so it goes
  to the lead under the Escalation rule. The wait lesson repeats PR #196, #219, #226, #233, #234, #238, #239
  and #240. The wording-check lesson is new; it is related to PR #226 (docs steps check their references), but
  it is about external package behaviour. This entry also corrects the PR #239 entry's repeat check.

### 2026-11-25: PR #245 (issue #243) Tester role: mutation check and App.Tests scope

- **Cost and friction:** none. Single docs-writer run (sonnet) for the agent file, one reviewer run (sonnet); no CI or review fix rounds. Reviewer agreed that reviewer.md stays unchanged.
- **Lessons:** A guard test must fail with the guard removed (mutation check); the tester now does this and reports it. The tester's scope now includes NexGrades.App.Tests, so the lead no longer needs a scope note in the brief.
- **Repeat check:** none (this PR is the escalation of the repeat in PR #212 and PR #238).

### 2026-11-25: PR #240 (issue #194) Localization nits

- **Cost and friction:** 4 role-agent runs: csharp-coder (sonnet), tester (sonnet), reviewer (sonnet) and docs-writer
  (haiku); no architect. No CI fix round and no denied actions. One review round gave no blockers or majors and two
  minors: a sibling German tooltip still had the old wording (filed as a follow-up issue), and no tests pin the
  resource strings of items 3 and 6. Nothing in the review was a blocker that a role should have caught. The
  orchestrator reported the csharp-coder as BLOCKED after about 2.5 hours, because it counted background sleep rounds
  as elapsed time. Real time (`date`) showed about 12 minutes, and the lead corrected the report.
- **Lessons:**
  - Judge a stalled agent by `date` and file modification times, never by counting sleep rounds.
  - When a wording changes, search every language's resource file and the XAML for the old text, so no sibling is left behind.
  - Name in the tester brief each changed resource string that needs a test, or say why none is pinned.
- **Repeat check:** the first lesson repeats PR #226, PR #219 and PR #196 (a BLOCKED report judged by round count); it
  goes to the lead under the Escalation rule. The sibling-text lesson is related to PR #219 (sibling dialogs) but is not
  the same lesson. The tester-brief lesson is new.

### 2026-11-25: PR #239 (issue #225) Aspire upgrade to 17.0.0

- **Cost and friction:** no CI fix round. Wait rounds for CI were judged by counted sleep rounds, which returned almost
  instantly; the orchestrator wrongly reported `BLOCKED: CI timeout` while the real clock had advanced only minutes.
  Review: opus reviewer gave "Ready to merge" with four minors, all fixed in a docs/config commit and re-reviewed by
  haiku (ready to merge). Deviation: `Aspire.AppHost.Sdk` 17.0.0 is obsolete (ASPIRE012 error), so the AppHost moved to
  `Microsoft.NET.Sdk` with explicit package references and no `ProjectReference` to the App; this was found only at
  build time. The AGENTS.md layout table cell for the AppHost had to be corrected, and the reviewer found a wrong
  "no minimum" comment on the UserSecrets pin that the coder had written. Other review findings per role: the
  csharp-coder wrote an inaccurate Dependabot reason comment; the docs-writer left CONTRIBUTING.md saying the Aspire SDK
  comes from NuGet, which the reviewer caught. Agent runs: csharp-coder (sonnet) 1, reviewer opus 1 and haiku 1,
  docs-writer haiku 3 (including this entry). The coder run was slow because builds competed with other worktrees.
  Lead verification: the orchestrator's final report never reached the lead, so the lead merged `origin/dev`
  (retrospective conflict only, resolved by docs-writer on haiku) and ran a new opus review at the head, which found
  no blockers or majors (2 minors and 3 nits, filed as #244). The PR body said the AppHost trial-run processes were
  stopped, but the AppHost, its DCP processes and a SQLite Web Docker container kept running for about 4.5 hours.
  They locked the AppHost build output in the worktree until the lead stopped them with the owner's OK.
- **Lessons:**
  - Wait on a real deadline (a loop on `date` or epoch seconds against the check runs), never by counting sleep rounds.
  - Check a pinned SDK or package for obsolescence (for example a diagnostic such as ASPIRE012) before briefing a coder.
  - Have the docs step search the whole repository for statements the change makes false, not only the files it names.
  - Have the coder check its own comments (version minimums, reasons) against the source before handing back.
  - Don't run builds for several worktrees at the same time; they compete for the same resources and slow every run.
  - An agent that starts the AppHost stops the whole process tree (including DCP and any containers) and checks with
    a process list that nothing from the worktree is still running before it reports.
- **Repeat check:** the background-wait lesson repeats PR #196, #207, #219, #226, #233 and #234; it is escalated to the
  lead under the Escalation rule. The docs-miss lesson is related to PR #226 (a docs step that did not check its code
  references), but it is not the same miss. The parallel-build lesson is related to PR #228 and PR #235 (builds in the
  same worktree, handled by PR #237); builds in separate worktrees slowing each other down is new.

### 2026-11-25: PR #238 (issue #236) Test that a superseded Classes overview load never sets HasLoaded

- **Cost and friction:** about 5 role-agent runs: tester (sonnet) twice, reviewer (haiku) twice and docs-writer
  (haiku) once. The orchestrator mistook fast-returning background sleep rounds for elapsed CI time and reported a
  false "CI timeout"; the lead corrected it. The first version of the two tests passed even with the production
  version guard removed: the gate held the years read, so the superseded run was cancelled by the newer command run
  and threw `OperationCanceledException` before it reached the guard. The haiku reviewer caught this as a major
  (unconfirmed), and a mutation check by the tester confirmed it. The tests were reworked to gate on the class query
  and to start the superseded run with an uncancelled token, via reflection. The tester should have run that mutation
  check itself before reporting the tests as done. One review round with a major, then one re-review: "Ready to
  merge". The tester role is limited to `NexGrades.Tests`, so the lead's explicit scope note was needed for
  `NexGrades.App.Tests`.
- **Lessons:**
  - A new test for a guard or branch is not done until a mutation check (remove the guard, the test must fail) has
    run; put this in the tester brief.
  - Count CI wait rounds against a real clock (loop on `date` with a deadline and poll the check-runs API), never by
    the number of sleep calls.
  - For latest-request-wins loads, a test that goes through the command cancels the older run first; reach the guard
    by starting the older run with an uncancelled token.
  - Name the test project in the tester brief when it is outside `NexGrades.Tests`.
- **Repeat check:** the CI-clock lesson repeats PR #196, PR #219, PR #226, PR #233 and PR #234, so it goes to the lead
  under the Escalation rule. The guard-isolation lesson repeats PR #212. The mutation-check and project-scope lessons
  are new.

### 2026-11-25: PR #237 (issue #224) Orchestrator waits by the real clock, one builder per worktree

- **Cost and friction:** none blocking: no retries, no blocked agents and no CI fix round. One review round (sonnet
  reviewer) gave "Ready to merge" with three minor clarity findings, left as they were: the loop deadline and the
  `started_at` source are not the same clock, one sentence is duplicated, and one worktree rule is repeated. Three
  role-agent runs: docs-writer (haiku) for the two agent and skill file edits and for this entry, and reviewer
  (sonnet). No architect, csharp-coder or tester. The sandbox clock barely moved during the run: `date` advanced by
  seconds while waits of many minutes were requested, so counted sleep rounds are no measure of elapsed time. No App
  code changed, so no smoke start. The lead's check showed the clock was correct: the background sleeps returned almost at once, so the waits were short, not frozen.
- **Lessons:**
  - Judge a CI timeout by `date` against the run's `started_at`, never by the count of sleep rounds or the requested
    wait time.
  - Give each loop deadline one clock source, and check a workflow file for duplicated sentences before the review.
- **Repeat check:** the round-count lesson repeats PR #234, PR #228, PR #219, PR #207 and PR #196; it goes to the lead
  under the Escalation rule. The duplicate-sentence lesson is new.

### 2026-11-25: PR #235 (issue #178) Empty state on the overview pages only after the first load

- **Cost and friction:** 7 role-agent runs: csharp-coder twice, ui-designer, tester, reviewer (all sonnet), and
  docs-writer twice on haiku (once for the retrospective entry). No architect and no CI fix round. The first clean,
  non-incremental build failed on MA0051 (the Classes load method was 66 lines, limit 60); an earlier incremental build
  had hidden it, so an extra csharp-coder run extracted `ApplyLoad`. The ui-designer ran while the csharp-coder was
  still editing the same file, saw a half-edited file and reported a false build break; the orchestrator verified the
  tree with its own `--no-incremental` build. The docs-writer's late edit needed a second docs commit. One review
  round gave "Ready to merge" with no blockers or majors and two minors; the first (a failed load shows the empty
  state) is deliberate. After a lead session change the reviewed SHA was not recorded in the handover, so the lead
  ran a second review (sonnet) at the head `46a9731`: Ready to merge, no blockers or majors, four minors (an untested
  superseded-load case for Classes became follow-up issue #236; the others need no action). The lead's own
  `-warnaserror` build, started while that reviewer built in the same worktree, reported one transient error; a
  rebuild afterwards had 0 warnings and 0 errors. Lead smoke start pass at `46a9731`. Role-agent results arrived
  with long delays, but the notes do not say whether the runs were in the background.
- **Lessons:**
  - Check a C# change with a non-incremental build (`dotnet build --no-incremental`) before handing back; an
    incremental build can hide analyzer failures such as MA0051.
  - Run each role agent to completion before the next one reads the same worktree, and let the orchestrator confirm
    the build itself.
  - Run docs-writer to completion before the docs commit, so its late edit does not need a second commit.
  - Record the reviewed SHA and the smoke-start SHA in the handover, so a new lead session need not repeat the review.
  - Don't build in a worktree while another agent builds there; parallel builds lock files and report false errors.
- **Repeat check:** the concurrent-worktree lesson repeats PR #228 (ui-designer and tester in the same solution). The
  docs-writer timing lesson repeats PR #202 and PR #232, so it goes to the lead under the Escalation rule. The
  analyzer-before-handback lesson is new. The parallel-build lesson repeats this PR's own
  ui-designer/csharp-coder overlap and PR #228. The handover-SHA lesson is new.

### 2026-11-25: PR #234 (issues #171, #172, #193, #197) Docs and config minors

- **Cost and friction:** 3 role-agent runs: docs-writer (haiku) for the edits, reviewer (haiku), docs-writer (haiku) for this entry; no architect, coder or tester. No CI fix round, one review round with two minor findings (a version number in a comment for an unpinned transitive package that can go stale; a commit trailer model name, which was the lead's verbatim attribution line and was kept). No smoke start (no App code). Issue #172 had to be adjusted by the lead because PR #223 had made its premise stale; the orchestrator verified TFMs in the local NuGet cache instead of trusting the issue. The #171 CONTRIBUTING.md line was already pinned, so only the update alternative was added.
- **Lessons:**
  - Re-check bundled follow-up issues against current dev before briefing; one of four was already partly done or stale.
  - The orchestrator's wait rounds do not advance wall-clock time visibly; judge CI by started_at and check runs, not by the number of sleeps.
- **Repeat check:** none.

### 2026-11-25: PR #233 (issues #164 and #166) Doc fixes and too-long class name hint in the rollover dialog

- **Cost and friction:** 5 role-agent runs, all on sonnet except docs-writer on haiku: csharp-coder, ui-designer,
  tester, reviewer and docs-writer. No architect was needed. No CI fix round. One review round gave no blockers or
  majors and three minors, none needing action. The csharp-coder deviated from the brief on purpose: the brief asked
  it to reuse the `Classes_` resource key, but the localization rules require area-prefixed keys, so it added a new
  key with the same text in both languages. Background waiting was slow because the completion notifications of
  sleep rounds arrived late.
- **Lessons:**
  - Check a brief's resource key reuse against the key-naming rule in the UI text and localization page before
    sending the brief.
  - Judge background waiting by `date` and file modification times, not by the number of sleep rounds.
- **Repeat check:** the background-wait lesson repeats PR #228, PR #219, PR #207 and PR #196. The key-reuse lesson is
  new; it is related to PR #205 (say in the ui-designer brief whether resource keys are in scope), but it is not the
  same lesson.

### 2026-11-25: PR #232 (issue #227) Classes year filter follow-ups

- **Cost and friction:** 7 role-agent runs: csharp-coder (sonnet), tester (sonnet), docs-writer (haiku) three times,
  reviewer (sonnet); no architect. No CI fix round. One review round with no findings. No smoke start (tests, Domain
  and docs only). The first docs-writer run ran in parallel with the csharp-coder, so its docs said the order of equal
  start dates was undefined while the code added an `Id` tiebreaker; a second run fixed it. Two further docs-writer
  runs fixed a dropped word and an extra blank line at the end of `releasing.md`.
- **Lessons:**
  - Run docs-writer after the csharp-coder when the docs describe the behaviour the coder is changing.
  - Brief docs-writer on CRLF files with explicit end-of-file expectations.
- **Repeat check:** PR #202 (docs-writer run in parallel with the code it documented). PR #205 followed the lesson; this
  PR repeats it, so it goes to the lead under the Escalation rule. The CRLF lesson is new.

### 2026-11-25: PR #230 (issue #209) Guidance for async loads in view models

- **Cost and friction:** 3 role-agent runs (docs-writer on sonnet, reviewer on sonnet, docs-writer on haiku). No retries
  and no CI fix round. One review round gave no blockers or majors and two minors, both filed as a follow-up issue
  instead of fixed, to avoid another review pass: a checklist rule is worded stricter than `GradeSheetViewModel` follows
  (`YearLock.ShowAsync` is awaited without a version re-check), and a testing bullet claims a message assertion that the
  Classes test does not make. The docs-writer (sonnet) wrote the page and the two agent-file lines in one run, after
  reading the four view models and their tests, and noted the Warning vs Error log levels itself. Docs-only: no App
  change, so the smoke start does not apply. The PR needs the owner's OK because it changes `.claude/agents`.
- **Lessons:**
  - Check each rule in a docs page against the code it cites before the first review; a rule stricter than the reference code costs a review round.
  - Check each test claim in a docs page against the test it names before the first review.
  - A change to `.claude/agents` waits for the owner's OK before it merges.
- **Repeat check:** the docs-matches-code lesson repeats PR #226 (have the docs step check its code references), so it
  goes to the lead under the Escalation rule. The owner's OK lesson is new. The lead's `retrospective` skill check after
  the merge is authoritative.

### 2026-11-25: PR #229 (issue #218) Clarify Velopack/vpk bump, labels and grouping in dependabot docs

- **Cost and friction:** 5 role-agent runs on 2 models: csharp-coder (sonnet) for the yml comments, docs-writer (haiku)
  three times (for releasing.md, for the post-review wording fix made with this entry, and for a count correction),
  reviewer (haiku) once. No CI fix round, no denied actions. The reviewer gave "Ready to merge" with two minors in the
  docs-writer's wording (a 121-character line, and "one grouped pull request" wrong for NuGet, which has two groups);
  both fixed in the PR. The csharp-coder and docs-writer ran in parallel on different files without conflict. Sleep
  rounds returned instantly, so the wait for CI and the reviewer was spent on many short polls.
- **Lessons:**
  - When a docs sentence states a count (one group, one PR), check it against the config it describes.
  - Give docs-writer the exact line limit up front.
- **Repeat check:** none.

### 2026-11-24: PR #228 (issue #220) Notes export dialog keeps Export visible

- **Cost and friction:** 3 role-agent runs plus the review (ui-designer sonnet, tester sonnet, reviewer sonnet); no
  architect, and no docs-writer run was needed for the code. No CI fix round (CI result is recorded in the PR). One
  review round with no blockers or majors and two minors: `TryCreateRequest` raised `PropertyChanged` through
  `Revalidate`, and the click test relied on WPF-UI's button command wiring. The ui-designer's solution build hit a
  VSTHRD002 error in the tester's still-in-progress test file, because both agents worked in the same worktree at
  once; the tester fixed it. The tester could not assert on the `ShowAsync` task (a dispatcher frame made other tests
  flaky) and watched the synchronous `Closing` event instead. Background wait rounds again returned almost instantly;
  waiting was judged by file mtimes and running test hosts.
- **Lessons:**
  - Run ui-designer and tester one after the other when the tester's files are built in the same solution, or expect a
    transient build error from half-written tests.
  - Test a refused dialog click through the dialog's `Closing` event, not the `ShowAsync` task, in the shared STA test
    setup.
  - The fix for a sibling dialog was a copy of the #219 pattern: check the reference PR's follow-up list first.
- **Repeat check:** the background-wait lesson repeats PR #219, PR #207 and PR #196; the rest is new.

### 2026-11-24: PR #226 (issue #213) Classes overview: school year filter

- **Cost and friction:** 6 role-agent runs: csharp-coder, ui-designer, tester and reviewer on sonnet, and docs-writer
  on haiku twice. No CI fix round and no denied actions. One review round gave "Ready to merge" with no blockers or
  majors and four minors. Three of them: the docs "Code" list misses `SchoolYearService`, `GetYearsAsync` orders
  without a tiebreaker, and the fallback when the selected year disappears is untested. The csharp-coder also flagged
  that the class page has no `YearLock` bar, so the issue's "read-only for Closed years" does not hold today. This is
  documented; no lock logic was added. The orchestrator misjudged elapsed time by counting short sleep rounds and
  reported a stalled csharp-coder as BLOCKED; the lead corrected it by comparing `date` with file modification times.
  The smoke start passed at 1f3e9f3.
- **Lessons:**
  - Judge a stalled agent by `date` and file modification times, never by counting sleep rounds.
  - Before coding a lock-related issue, check that the page has the shared `YearLockBar`; a missing bar is a gap to
    document or file, not one to patch ad hoc.
  - Give the tester the fallback path (the selected item disappears) and the ordering tiebreaker as explicit cases.
  - Have the docs step check its code references against the services the change touches.
- **Repeat check:** none. The docs miss is related to the docs-brief lesson in PR #215, but it is a different miss.

### 2026-11-24: PR #219 (issue #210) Unlock dialog had no buttons

- **Cost and friction:** 4 role-agent runs (ui-designer on sonnet twice, reviewer on sonnet, docs-writer on haiku), and
  no architect, tester or csharp-coder run. The root cause was that the `ContentDialog` subclasses `UnlockYearDialog`
  and `ExportNotesDialog` did not get the WPF-UI implicit style, so they had no template and no button row. The first
  ui-designer run (sonnet) ran very long and was stopped by the usage limit without reporting; a second ui-designer
  run finished the work from the uncommitted state. The orchestrator ended once with a `BLOCKED` report and was
  resumed by the lead. Filing a follow-up issue through `issue_write` was denied by the permission classifier, so the
  follow-up was written as a PR comment instead. No CI fix round. The review had one round with no blockers or majors
  and two minors: `ExportNotesDialog` still hides its Export button while the range is invalid (the pattern this PR
  removed from the unlock dialog), and the regression test in `DialogChromeTests` does not cover the refusal path or
  the dark theme. The ui-designer should have checked sibling dialogs for the hidden-disabled-button pattern.
- **Lessons:**
  - A dialog button that a validation rule gates is disabled, not hidden; check sibling dialogs for the same pattern.
  - A regression test for a fix covers the refusal path and both themes, not only the happy path.
  - Hand back BLOCKED only when no role agent is still active, and judge waiting by the real clock (`date`) and file mtimes, not by round counts.
  - Background sleep rounds return much faster than their nominal time, so round counts understate the elapsed time.
- **Repeat check:** the background-wait lesson repeats PR #207 (the orchestrator ended before a background agent
  finished) and PR #196 (a BLOCKED hand-back judged by round count). That is a repeat; it goes to the lead under the
  Escalation rule. The hidden-button lesson is new.

### 2026-11-24: PR #217 (issue #214) AsSplitQuery for Sonar S8733

- **Cost and friction:** none (one coder run, one opus review, no CI fix rounds, no review findings; no tester run
  because behaviour did not change).
- **Lessons:**
  - For a mechanical analyzer fix, skip architect and tester.
  - Give the coder the transaction facts up front so it needs no discovery.
- **Repeat check:** none.

### 2026-11-24: PR #216 (issue #215) Simplify dependabot.yml and releasing.md

- **Cost and friction:** no retries: no CI fix round. One review round (haiku reviewer): no blockers or majors, and
  three minors, filed as one follow-up issue. The yml was written by csharp-coder (sonnet) and the docs by
  docs-writer (haiku), run in parallel because the files did not overlap. The yml could only be checked for YAML
  syntax (PyYAML); Dependabot's own semantics are confirmed only on its first run on GitHub. Reviewer minors: the
  `velopack` label no longer lands on the Velopack package PR, the manual bump docs did not name the files, and one
  wording was imprecise. The docs-writer could have caught the file names with a fuller brief. Orchestrator: polling
  CI with several overlapping background sleeps produced many redundant notifications. Four role-agent runs plus this
  entry run.
- **Lessons:**
  - Check each label or group rule in a Dependabot config against the PRs it is meant to match, not only the YAML syntax.
  - Name the exact files in a docs brief, and have the docs step list the files it changed.
  - Poll CI with one sleep per round, not several overlapping background sleeps.
- **Repeat check:** none. The overlapping-sleep polling is new; the background role agent lesson (#198, #202, #205, #207)
  is not repeated here.

### 2026-11-24: PR #212 (issues #206, #208) View-model load race guards

- **Cost and friction:** 5 role-agent runs (csharp-coder on sonnet twice, tester on sonnet, docs-writer on haiku,
  reviewer on sonnet), plus this entry on haiku. No CI fix round. The tester found a real bug in production code: a
  cancelled, superseded Classes load escaped as `TaskCanceledException` through the `[RelayCommand]` and would have
  crashed the app. It went to csharp-coder as a fix round, and the tests were then reworked to go through the real
  command path. The overlap guard already existed in `GradeSheetViewModel` and `StudentGradesViewModel`, but was
  missing in the Classes and Home view models; the review of #205 and #207 caught it only afterwards. The reviewer
  (sonnet) gave no blockers or majors and three minors, left unfiled: a stale failing run still logs a Warning; a
  pending "Not now" is lost if the winning refresh fails; and the Classes test passes through the cancel path rather
  than isolating the version guard. The coder and tester runs were slow, with many wait rounds.
- **Lessons:**
  - Every async load triggered by a property change or navigation needs a version counter (latest request wins) and a catch-and-log.
  - A `[RelayCommand]` with a `CancellationToken` must handle the cancellation of a superseded run.
  - Test the version guard in isolation; a test that passes through the cancel path does not prove it.
- **Repeat check:** the overlap guard lesson also appears in PR #205 (rapid toggle) and PR #207 (an action during an
  in-flight load). It is escalated as issue #209 (reference documentation), so not raised again here.

### 2026-11-24: PR #211 (issues #204 and #203) Orchestrator workflow lessons

- **Cost and friction:** 6 role-agent runs: docs-writer on sonnet twice plus once for review fixes (three runs),
  reviewer on sonnet twice, docs-writer on haiku for this entry. No CI fix round and no denied actions. Round 1 of
  the review gave 1 major and 3 minors: the new rule "smoke start at the reported head SHA" conflicted with the
  retrospective entry commit that comes after it; the orchestrator should have checked the new rules against steps
  12 and 13 before the first review. Round 2 gave "Ready to merge" with three minors left (smoke-start skill intro
  does not mention the retrospective-only exemption, env vars removed instead of restored, notes drafted before the
  last CI waits). The docs-writer is slow on large multi-file briefs (about 15 minutes). The orchestrator stayed
  alive for every role agent through background sleep rounds, as the new rule says.
- **Lessons:**
  - When a PR adds a rule to the workflow files, check it against the later steps (12, 13, final report) before the
    first review.
  - Split a many-file docs brief into smaller briefs to cut wall time.
- **Repeat check:** none new; the background role agent lesson (#198, #202, #205, #207) is what this PR fixes.

### 2026-11-24: PR #207 (issue #162, part 3 of 3) Home year-end reminder card

- **Cost and friction:** 10 role-agent runs (architect, csharp-coder twice, ui-designer, tester twice, docs-writer
  twice including this entry, reviewer twice), all on sonnet except docs-writer on haiku. The smoke start ran twice
  and passed both times. No CI fix round. The first review gave 1 major and 3 minors. The csharp-coder caught only
  `DbUpdateException` and `InvariantViolationException` on a read path, but a failed read throws `DbException` or
  `InvalidOperationException`; the reviewer found it, and the coder should have used the existing catch pattern for
  view-model loads. The second review gave "Ready to merge" with two minors left unfixed: a small race when "Not now"
  is pressed during the first in-flight refresh, and a culture-dependent date assertion in a test. The tester left a
  redundant `AddHours(0)`. The architect's plan was accurate; the orchestrator decided its open questions (past
  tense after the end date, reuse of the wizard button text). The orchestrator's first attempt ended early because it
  did not stay alive for the architect's background completion, and the lead resumed it (see #204).
- **Lessons:**
  - Brief csharp-coder to copy the existing catch pattern for view-model loads; a read can throw `DbException` or `InvalidOperationException`.
  - An action that can run during an in-flight load needs the same overlap guard as a rapid toggle.
  - Tests that assert a formatted date must fix the culture.
- **Repeat check:** background role agents, also in PR #198, #202 and #205; escalated as #204, so not raised again here.
  The overlap guard lesson also appears in PR #205 (a repeat; it goes to the lead under the Escalation rule).

### 2026-11-24: PR #205 (issue #162, part 2 of 3) Classes overview status toggle

- **Cost and friction:** 6 role-agent runs (csharp-coder, ui-designer and tester on sonnet, reviewer on sonnet,
  docs-writer on haiku twice), plus this entry run on haiku. No CI fix round and no denied actions. The review gave
  "Ready to merge" with no blockers or majors and three minors: a rapid toggle could start an overlapping reload,
  `StatusText` did not refresh on a language change, and the docs section mixed English and German labels. The
  ui-designer added one resource key (the status header) beyond its XAML-only scope; the coder left the XAML to the
  ui-designer on purpose. Role agents ran in the background again, although the brief said foreground, and were
  awaited through notifications. The first smoke-start log filter was buggy (PowerShell `TryParse` into a typed
  null) and was rerun with a fixed script. The lead corrected mid-run that the `dependabot.yml` check is a normal
  gate, not an exempt one.
- **Lessons:**
  - Role agents run in the foreground when the brief says so; this is the third occurrence, so escalate it.
  - A ui-designer brief must say whether resource keys are in scope; a key added outside that needs the coder's review.
  - A rapid input that starts an async reload needs an overlap guard, and view-model text must refresh on a language change.
  - Check a log filter against a known line before trusting an empty result from it.
  - Run docs-writer after the UI work, as PR #202 asked; this PR did.
- **Repeat check:** background role agents, also in PR #198 and PR #202 (escalation applies). The docs-writer ordering
  lesson from PR #202 was followed here, so it is not repeated.

### 2026-11-24: PR #202 (issue #162, part 1 of 3) Edit the Planned school year

- **Cost and friction:** 12 agent runs (architect opus 1, csharp-coder 1, ui-designer 1, tester 2, docs-writer 3,
  reviewer 2, plus one wasted haiku "wait" call). The docs-writer ran in parallel with the ui-designer and described
  the old XAML, so it had to run again. The XAML still bound a removed view-model property (`IsNextYearEditable`) and
  the build did not fail; the csharp-coder noticed it and the ui-designer removed the binding. The opus reviewer found
  two minors at the first commit; the fix (docs and a test) was reviewed only by haiku. Role agents again ran in the
  background although the brief said foreground. The smoke start ran on the tree before the first commit, and the lead
  re-ran it at the final head. The orchestrator was started before the retrospective step existed, so the lead added
  this entry.
- **Lessons:** run docs-writer after the UI work, not in parallel with it, when it documents the UI. A XAML binding to
  a missing property is a silent runtime failure, so a removed view-model property needs a XAML search. Run the smoke
  start at the head SHA that will be reported.
- **Repeat check:** role agents running in the background despite a foreground brief, also in PR #198. That is a
  repeat; it goes to the lead under the Escalation rule.

### 2026-11-24: PR #198 (issue #173) Workflow retrospective log and skill

- **Cost and friction:** the role agents ran in the background despite the brief. One owner round was needed
  because the skill left the commit route open.
- **Lessons:** a skill that tells the lead to commit must name the route.
- **Repeat check:** none.

### 2026-11-24: PR #196 (issue #169) Handoff skill

- **Cost and friction:** the orchestrator reported `BLOCKED: CI timeout` after 30 rounds on a Markdown-only PR.
  CI was only slow and finished green; the lead re-checked and merged. The reviewer (haiku) found 2 minors:
  `HANDOVER.md` was not in `.gitignore` (filed as #197).
- **Lessons:** slow CI is not a failure; the lead re-checks the check runs before acting on a timeout.
- **Repeat check:** none.

### 2026-11-24: PR #195 (issue #170) Dependabot configuration

- **Cost and friction:** GitHub's validator rejected `target-branch`, `commit-message` and
  `open-pull-requests-limit` on multi-ecosystem member entries (one fix round). The first review found a major:
  duplicate nuget entries. The orchestrator reported MERGE-READY while two non-required "Automatic Dependency
  Submission (NuGet)" jobs failed (Linux restore of the Windows-only projects). An owner decision followed, then a
  second orchestrator round with `EnableWindowsTargeting`.
- **Lessons:** read the failing check's annotations (public API) before reporting. MERGE-READY needs every check
  green, so a failing non-required check is a question for the lead, not a caveat.
- **Repeat check:** none.
