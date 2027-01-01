namespace NexGrades.UiTests.Seeding;

/// <summary>
/// The grade sheet a test starts with: one class, one subject with a written and an oral category, the assessments and
/// the students with their grades.
/// </summary>
/// <param name="WrittenWeight">The weight of the written category in percent; the oral one has the rest.</param>
/// <param name="Written">The titles of the written assessments.</param>
/// <param name="Oral">The titles of the oral assessments.</param>
/// <param name="Students">The students.</param>
internal sealed record SheetPlan(int WrittenWeight, string[] Written, string[] Oral, params SheetStudent[] Students)
{
    public const string ClassName = "7x-Test";
    public const string SubjectName = "Testkunde";
    public const string WrittenCategory = "Written";
    public const string OralCategory = "Oral";
    public const string LastName = "Muster";

    private const int DaysBetweenAssessments = 7;

    /// <summary>
    /// The last day of the school year, for a year that is ending or over. Without it, it is the year that contains today.
    /// </summary>
    public DateOnly? LastDay { get; init; }

    /// <summary>The name the class has in the next year, if the year is closed already. Otherwise it is still Active.</summary>
    public string? ClosedAndRolledForwardAs { get; init; }

    /// <summary>Adds what a scenario needs besides the sheet: gets the book, the id of the class and of its subject.</summary>
    public Func<GradeBook, int, int, Task>? More { get; init; }

    /// <summary>The label of the school year; known once the database is seeded.</summary>
    public string YearLabel { get; private set; } = string.Empty;

    /// <summary>The first day of the school year; known once the database is seeded.</summary>
    public DateOnly FirstDay { get; private set; }

    /// <summary>
    /// The date of a planned assessment: one a week, in the order of the plan. Without a title, the first day of the year.
    /// </summary>
    public DateOnly DateOf(string? title) =>
        title is null ? FirstDay : FirstDay.AddDays(DaysBetweenAssessments * (1 + Array.IndexOf([.. Written, .. Oral], title)));

    /// <summary>Fills a new database with this plan.</summary>
    public async Task SeedAsync(string databasePath)
    {
        var book = await GradeBook.CreateAsync(databasePath, LastDay);
        FirstDay = book.FirstDay;
        YearLabel = book.YearLabel;

        var classId = await book.AddClassAsync(ClassName);
        var subjectId = await book.AddSubjectAsync(
            classId, SubjectName, "TK", (WrittenCategory, WrittenWeight), (OralCategory, 100 - WrittenWeight));

        var assessments = new List<int>();
        foreach (var title in Written)
        {
            assessments.Add(await book.AddAssessmentAsync(subjectId, WrittenCategory, title, DateOf(title)));
        }

        foreach (var title in Oral)
        {
            assessments.Add(await book.AddAssessmentAsync(subjectId, OralCategory, title, DateOf(title)));
        }

        foreach (var student in Students)
        {
            var studentId = await book.AddStudentAsync(classId, student.FirstName, LastName, DateOf(student.JoinedWith));
            var tokens = student.Grades.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < tokens.Length; i++)
            {
                if (!string.Equals(tokens[i], ".", StringComparison.Ordinal))
                {
                    await book.AddGradeAsync(assessments[i], studentId, tokens[i]);
                }
            }

            if (student.LeftWith is not null)
            {
                await book.LeaveAsync(classId, studentId, DateOf(student.LeftWith));
            }

            if (student.IsExempt)
            {
                await book.ExemptAsync(subjectId, studentId);
            }
        }

        if (More is not null)
        {
            await More(book, classId, subjectId);
        }

        if (ClosedAndRolledForwardAs is { } nextName)
        {
            await book.CloseYearAsync(classId, nextName);
        }
    }
}
