using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class CoreFlowTests
{
    private const string ClassName = "7x-Test";
    private const string SubjectName = "Testkunde";
    private const string FirstName = "Testvorname";
    private const string LastName = "Testnachname";

    [UiTheory]
    [UiVariants]
    public void Create_ListsClassSubjectAndStudent(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        AppSession.Run("core-flow", variant, onboarding: false, app =>
        {
            app.ClickWithMouse("Nav.Classes");
            app.Click("Classes.Add");
            app.Type("Class.Name", ClassName);
            app.Screenshot("class-new");
            app.Click("Class.Save");
            app.WaitForRow("Classes.Grid", ClassName);
            app.Screenshot("classes-filled");

            app.ClickWithMouse("Nav.Subjects");
            app.Click("Subjects.Add");
            app.Type("Subject.Name", SubjectName);
            app.Type("Subject.ShortCode", "TK");
            app.Screenshot("subject-new");
            app.Click("Subject.Save");

            // A new subject is offered to the existing classes; not part of this test.
            _ = app.Element("Dialog.SelectItems.List");
            app.Screenshot("subject-assign-dialog");
            app.ClickDialogButton(variant.Text("Common_Cancel"));
            app.WaitForRow("Subjects.Grid", SubjectName);
            app.Screenshot("subjects-filled");

            app.ClickWithMouse("Nav.Students");
            app.Click("Students.Add");
            app.Type("Student.FirstName", FirstName);
            app.Type("Student.LastName", LastName);
            app.Choose("Student.Class", ClassName);
            app.Screenshot("student-new");
            app.Click("Student.Save");
            app.WaitForRow("Students.Grid", FirstName, LastName, ClassName);
            app.Screenshot("students-filled");
        });
    }
}
