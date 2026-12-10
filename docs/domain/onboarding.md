# First-start onboarding

A short guided path for an empty grade book: it shows the Active school year, then creates a first class, a first
subject assigned to that class, and a first student enrolled in it, and ends with links to the class page and the
grade sheet. It adds no business rule: every write goes through `ClassService`, `SubjectService`,
`SubjectAssignmentService` and `StudentService`, so the usual rules and limits apply.

## When it is offered

- The progress is `UserSettings.OnboardingState` in `settings.json`: `NotStarted` (also when the property is missing),
  `Completed` or `Dismissed`. See [Updates, backups and settings](updates-backups-and-settings.md).
- When the main window opens Home, `ApplicationHostService` first awaits `AbandonedResetNotice.ShowIfAbandonedAsync`
  (the one-time dialog shown when a scheduled database reset was abandoned at startup), so the onboarding never
  opens behind that dialog, and then calls `OnboardingCoordinator.OfferIfDueAsync`, which opens the onboarding page
  when the state is `NotStarted` and `OnboardingService.IsGradeBookEmptyAsync` finds no class group, class instance,
  subject or student in any year or status. School year rows do not count, because the app creates an Active year
  by itself. Any failure of this check means "not due"; it never stops the start.
- The Settings page has **Start first steps again**, which opens the onboarding regardless of the state and of what
  the grade book holds.
- After an applied database reset (see [Reset database](updates-backups-and-settings.md#reset-database)),
  `StartupDatabaseMigrator` sets the state back to `NotStarted` at the next start; the other settings are kept.
  **Reset settings** keeps the state.

## Behaviour

- Steps: Welcome, School year (read-only), Class, Subject, Student, Done. Class, Subject and Student can be skipped.
  What a step created stays, whatever happens later.
- Continue on the School year step is disabled while there is no Active school year, so the onboarding cannot go on
  without one.
- Leaving before Done (close button, sidebar, back) records `Dismissed`, unless the state is already `Completed`.
  Typed, unsaved input asks first, like the form pages ([Navigation and leave guards](navigation-and-leave-guards.md)).
  Reaching Done records `Completed`; a failed save is reported on a snackbar.
- Closing the main window while the onboarding is open does not record `Dismissed`; the state stays `NotStarted`, so
  the onboarding is offered again at the next start while the grade book is still empty (once anything is created, it
  is no longer offered).
- The subject gets the default bucket template. If it is created but the assignment to the class fails, the step keeps
  its input locked and "Create" retries only the assignment, so no second subject is made.
- Without a class (step skipped) the subject is created unassigned, and on the student step "Create" stays disabled,
  so only "Skip" works.
- The page is transient. Coming back to it, for example with the back button from the class page, shows the welcome
  step again.
- Log messages are constant. The view model passes the exception itself to the log, where the file log redacts Domain
  exception messages; `OnboardingCoordinator` logs only the exception type. No log line carries a name or an id.

## Code

- `NexGrades.Domain/Onboarding/OnboardingService.cs`, `OnboardingState.cs`
- `NexGrades.App/Features/Onboarding/`
- `NexGrades.App/Infrastructure/StartupDatabaseMigrator.cs` (state reset after a database reset)
