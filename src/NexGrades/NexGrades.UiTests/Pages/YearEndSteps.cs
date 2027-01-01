using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests.Pages;

/// <summary>What a teacher does and sees in the guided flow that ends a school year.</summary>
internal sealed class YearEndSteps(AppSession app)
{
    public const string Classes = "SchoolYear.Classes.List";
    public const string ClosedYears = "SchoolYear.ClosedYears.List";
    public const string Blocking = "SchoolYear.Readiness.BlockingList";
    public const string Warnings = "SchoolYear.Readiness.WarningList";

    private AppVariant Variant => app.Variant;

    /// <summary>Opens the School year page at its overview.</summary>
    public void Open()
    {
        app.Navigate("Nav.SchoolYear");
        _ = app.Element("SchoolYear.Start");
    }

    /// <summary>Opens the page and starts the flow, which goes to the first step that is not done.</summary>
    public void Start()
    {
        Open();
        app.Click("SchoolYear.Start");
    }

    /// <summary>Waits until the form proposes, or shows, this next year.</summary>
    public void ExpectNextYear(string label, DateOnly firstDay, DateOnly lastDay)
    {
        app.WaitForValue("SchoolYear.NextYear.Label", label);
        ExpectDate("SchoolYear.NextYear.First", firstDay);
        ExpectDate("SchoolYear.NextYear.Last", lastDay);
    }

    /// <summary>Creates the next year as the form shows it, which leads to the classes.</summary>
    public void CreateNextYear()
    {
        app.Click("SchoolYear.NextYear.Create");
        _ = app.Element(Classes);
    }

    /// <summary>Chooses to roll a class forward and checks the name the app suggests for it.</summary>
    public void ChooseRollForward(string className, string suggestedName)
    {
        app.ChooseInEntry(Classes, className, Variant.Text("SchoolYears_Class_RollForward_A11y"));
        Assert.Equal(suggestedName, app.ValueInEntry(Classes, className, Variant.Text("SchoolYears_Class_NewName_A11y")));
    }

    public void TypeNextName(string className, string name) =>
        app.TypeInEntry(Classes, className, Variant.Text("SchoolYears_Class_NewName_A11y"), name);

    /// <summary>Checks the name that is typed for a class and not applied yet.</summary>
    public void ExpectNextName(string className, string name) =>
        Assert.Equal(name, app.ValueInEntry(Classes, className, Variant.Text("SchoolYears_Class_NewName_A11y")));

    public void ChooseArchive(string className, bool endCohort)
    {
        app.ChooseInEntry(Classes, className, Variant.Text("SchoolYears_Class_Archive_A11y"));
        if (endCohort)
        {
            app.TickInEntry(Classes, className, Variant.Text("SchoolYears_Class_End"));
        }
    }

    /// <summary>Applies the choices of all classes and confirms it, which leads to the readiness check.</summary>
    public void Apply()
    {
        app.Click("SchoolYear.Classes.Apply");
        app.ClickDialogButton(Variant.Text("SchoolYears_Action_Apply"));
        _ = app.Element("SchoolYear.Readiness.Continue");
    }

    /// <summary>Waits until a class says that it was rolled forward under this name.</summary>
    public void ExpectRolledForward(string className, string nextName) =>
        app.WaitForTextInEntry(Classes, className, Variant.Format("SchoolYears_Class_RolledForward_Format", nextName));

    /// <summary>Waits until a class says that it was archived.</summary>
    public void ExpectArchived(string className) =>
        app.WaitForTextInEntry(Classes, className, Variant.Text("SchoolYears_Class_Archived"));

    /// <summary>Waits until the check says that there is nothing left to do.</summary>
    public void ExpectNothingBlocks()
    {
        app.WaitForText(Variant.Text("SchoolYears_Readiness_AllClear"));
        app.WaitForEnabled("SchoolYear.Readiness.Continue", enabled: true);
    }

    /// <summary>Confirms that the warnings were read and goes on to the last step.</summary>
    public void AcceptWarnings()
    {
        app.WaitForEnabled("SchoolYear.Readiness.Continue", enabled: false);
        app.Toggle("SchoolYear.Readiness.Acknowledge", on: true);
        app.Click("SchoolYear.Readiness.Continue");
        _ = app.Element("SchoolYear.Confirm.Close");
    }

    /// <summary>Closes the year and activates the next one.</summary>
    public void Close(string label, string nextLabel)
    {
        app.Click("SchoolYear.Confirm.Close");
        app.ClickDialogButton(Variant.Text("SchoolYears_Action_EndYear"));
        app.WaitForText(Variant.Format("SchoolYears_Close_Result_Format", label, nextLabel));
    }

    public string SubjectWithoutGrades(string className, string subject) =>
        Variant.Format("SchoolYears_Readiness_SubjectWithoutGrades_Format", className, subject);

    public string WeightsNotHundred(string className, string subject, decimal total) =>
        Variant.Format("SchoolYears_Readiness_WeightsNotHundred_Format", className, subject, total);

    public string StudentWithoutGrade(string className, string subject, string lastName, string firstName) =>
        Variant.Format("SchoolYears_Readiness_StudentWithoutGrade_Format", className, subject, lastName, firstName);

    public string ClassStillActive(string className) =>
        Variant.Format("SchoolYears_Readiness_ClassStillActive_Format", className);

    /// <summary>Opens the page on which a finding can be fixed.</summary>
    public void OpenFinding(string list, string finding) =>
        app.ClickInEntry(list, finding, Variant.Text("SchoolYears_Readiness_Open_Tooltip"));

    private void ExpectDate(string datePicker, DateOnly date)
    {
        var text = date.ToString("d", Variant.FormatCulture);
        Wait.Until($"the date {text} in {datePicker}", () => app.ValueOf(datePicker).StartsWith(text, StringComparison.Ordinal));
    }
}
