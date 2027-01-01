using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Pages;

/// <summary>What a teacher does and sees on the grade sheet of a <see cref="SheetPlan"/>.</summary>
internal sealed class GradeSheetSteps(AppSession app, SheetPlan plan)
{
    private const string Grid = "GradeSheet.Grid";
    private const string Assessments = "GradeSheet.Assessments";

    private AppVariant Variant => app.Variant;

    /// <summary>The name of the column with the subject average.</summary>
    public string Average => Variant.Text("Grades_Column_Average");

    /// <summary>The name of the column with the proposed final grade.</summary>
    public string Proposal => Variant.Text("Grades_Column_Proposal");

    /// <summary>The name of the column with the teacher's own final grade.</summary>
    public string FinalGrade => Variant.Text("Grades_Column_FinalGrade");

    /// <summary>Starts the app on a database with this plan and runs the steps.</summary>
    public static Task RunAsync(string testName, AppVariant variant, SheetPlan plan, Action<AppSession, GradeSheetSteps> test) =>
        AppSession.RunSeededAsync(testName, variant, plan.SeedAsync, app => test(app, new GradeSheetSteps(app, plan)));

    /// <summary>The name of the column of a planned assessment.</summary>
    public string Assessment(string title) => Assessment(title, plan.DateOf(title));

    /// <summary>The name of the column of an assessment.</summary>
    public string Assessment(string title, DateOnly date) =>
        Variant.Format("Grades_Column_Assessment_A11y_Format", title, date.ToString("d", Variant.FormatCulture));

    /// <summary>The name of the column with a category's single grades that belong to no assessment.</summary>
    public string OtherGrades(string category) => Variant.Format("Grades_Column_OtherGrades_Format", category);

    /// <summary>Goes to the sheet the way a teacher does: classes, the class, the grades of its subject.</summary>
    public void Open()
    {
        new ClassSteps(app).Open(SheetPlan.ClassName);
        OpenFromClass();
    }

    /// <summary>Goes to the sheet of a year that is not the Active one, or whose class is rolled forward already.</summary>
    public void OpenInYear()
    {
        new ClassSteps(app).OpenInYear(plan.YearLabel, SheetPlan.ClassName);
        OpenFromClass();
    }

    /// <summary>Opens the sheet from the page of the class.</summary>
    public void OpenFromClass()
    {
        app.ClickInEntry(null, SheetPlan.SubjectName, Variant.Text("Classes_ClassPage_Grades"));
        _ = app.Element(Grid);
    }

    /// <summary>Leaves the sheet for the page of the class and opens it again, so that it shows what is stored.</summary>
    public void Reopen()
    {
        app.Click("GradeSheet.Back");
        app.WaitUntilGone(Grid);
        OpenFromClass();
    }

    /// <summary>Hides the details below the sheet, which gives the sheet the height of the page.</summary>
    public void HideDetails() => app.Collapse("GradeSheet.Details");

    /// <summary>Clicks a cell, types and presses Enter.</summary>
    public void Enter(SheetStudent student, string column, string text)
    {
        app.ClickCell(Grid, student.RowName, Prefix(student, column));
        app.TypeKeys(text);
        app.Press(VirtualKey.Enter);
    }

    /// <summary>Clicks a cell, types and presses Escape instead of saving.</summary>
    public void TypeAndCancel(SheetStudent student, string column, string text)
    {
        app.ClickCell(Grid, student.RowName, Prefix(student, column));
        app.TypeKeys(text);
        app.Press(VirtualKey.Escape);
    }

    /// <summary>Empties a cell: opens its editor, whose text is selected then, deletes it and presses Enter.</summary>
    public void Clear(SheetStudent student, string column)
    {
        app.ClickCell(Grid, student.RowName, Prefix(student, column));
        app.Press(VirtualKey.F2);
        app.Press(VirtualKey.Delete);
        app.Press(VirtualKey.Enter);
    }

    /// <summary>Clicks a cell, so that the details show its grade.</summary>
    public void Pick(SheetStudent student, string column) => app.ClickCell(Grid, student.RowName, Prefix(student, column));

    /// <summary>Waits until a cell shows this value, or nothing for an empty one.</summary>
    public void Expect(SheetStudent student, string column, string value) =>
        ExpectName(student, Variant.Format("Grades_Cell_AutomationName_Format", student.RowName, column, Shown(value)));

    /// <summary>Waits until a cell shows this value marked as voided.</summary>
    public void ExpectVoided(SheetStudent student, string column, string value) =>
        ExpectName(student, Variant.Format("Grades_Cell_Voided_AutomationName_Format", student.RowName, column, Shown(value)));

    /// <summary>Waits until a row shows these averages and this proposal; <see langword="null"/> stands for none.</summary>
    public void ExpectResult(SheetStudent student, decimal? written, decimal? oral, decimal? average, int? proposal)
    {
        Expect(student, CategoryAverage(SheetPlan.WrittenCategory), Number(written));
        Expect(student, CategoryAverage(SheetPlan.OralCategory), Number(oral));
        Expect(student, Average, Number(average));
        Expect(student, Proposal, proposal is { } grade ? grade.ToString(Variant.FormatCulture) : string.Empty);
    }

    /// <summary>Waits until a cell explains its state with this text, which the app shows as its tooltip.</summary>
    public void ExpectExplanation(SheetStudent student, string column, string text) =>
        Wait.Until($"the cell {column} of {student.RowName} to say '{text}'", () => string.Equals(
            app.FindCell(Grid, student.RowName, Prefix(student, column))?.Current.HelpText, text, StringComparison.Ordinal));

    /// <summary>Whether the sheet has a column with this name.</summary>
    public bool HasColumn(string column) =>
        app.CellNames(Grid, plan.Students[0].RowName).Any(name => name.StartsWith(Prefix(plan.Students[0], column), StringComparison.Ordinal));

    /// <summary>Waits until the sheet has, or no longer has, a column with this name.</summary>
    public void WaitForColumn(string column, bool exists) =>
        Wait.Until($"the column {column} to {(exists ? "appear" : "disappear")}", () =>
            app.CellNames(Grid, plan.Students[0].RowName).Count > 0 && HasColumn(column) == exists);

    /// <summary>Fills in the form for a new assessment.</summary>
    public void FillNewAssessment(string category, string title, DateOnly date)
    {
        app.Choose("GradeSheet.AddAssessment.Category", category);
        app.Type("GradeSheet.AddAssessment.Title", title);
        app.SetDate("GradeSheet.AddAssessment.Date", date);
    }

    /// <summary>Adds an assessment through the form.</summary>
    public void AddAssessment(string category, string title, DateOnly date)
    {
        FillNewAssessment(category, title, date);
        app.Click("GradeSheet.AddAssessment.Add");
        WaitForColumn(Assessment(title, date), exists: true);
    }

    /// <summary>Opens the form that changes an assessment.</summary>
    public void BeginEditAssessment(string column) => ClickAssessment(column, "Grades_EditAssessment_Header");

    /// <summary>Asks to void an assessment, which opens a dialog.</summary>
    public void BeginVoidAssessment(string column) => ClickAssessment(column, "Grades_Assessment_Void");

    /// <summary>Voids an assessment and confirms it.</summary>
    public void VoidAssessment(string column)
    {
        BeginVoidAssessment(column);
        app.ClickDialogButton(Variant.Text("Grades_Assessment_Void_Confirm_Primary"));
        app.WaitForText(Variant.Text("Grades_Assessment_Void_Success"));
    }

    /// <summary>Restores a voided assessment.</summary>
    public void RestoreAssessment(string column) => ClickAssessment(column, "Grades_Assessment_Restore");

    private void ClickAssessment(string column, string buttonKey) => app.ClickInEntry(Assessments, column, Variant.Text(buttonKey));

    private string CategoryAverage(string category) => Variant.Format("Grades_Column_CategoryAverage_Format", category);

    private string Number(decimal? average) => average?.ToString("0.00", Variant.FormatCulture) ?? string.Empty;

    private string Shown(string value) => value.Length == 0 ? Variant.Text("Grades_Cell_Empty") : value;

    /// <summary>What the name of a cell starts with, whatever its value.</summary>
    private string Prefix(SheetStudent student, string column)
    {
        const string Value = "\0";
        var name = Variant.Format("Grades_Cell_AutomationName_Format", student.RowName, column, Value);
        return name[..name.IndexOf(Value, StringComparison.Ordinal)];
    }

    private void ExpectName(SheetStudent student, string name)
    {
        try
        {
            Wait.Until($"the cell '{name}'", () => app.CellNames(Grid, student.RowName).Contains(name, StringComparer.Ordinal));
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"{ex.Message} The row has: {string.Join(" | ", app.CellNames(Grid, student.RowName))}", ex);
        }
    }
}
