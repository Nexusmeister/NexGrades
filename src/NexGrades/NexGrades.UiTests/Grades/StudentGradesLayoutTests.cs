using System.Windows.Automation;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>The Grades tab of a student in a small window, where the German texts are longest (#397).</summary>
public sealed class StudentGradesLayoutTests
{
    private const string Subject = "Gesellschaftswissenschaften";
    private const string Category = "Schriftliche Leistungsnachweise";
    private const string Title = "Schriftliche Wiederholung zur Entstehung der europäischen Nationalstaaten";

    [UiTheory]
    [UiVariants]
    public Task FinalGradeAndLongTitle_AreNotCutOff_InASmallWindowAsync(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        var student = new SheetStudent("Anna", string.Empty);

        return AppSession.RunSeededAsync("student-grades-narrow", variant, SeedAsync, app =>
        {
            new StudentGradesSteps(app).Open(student, Subject);

            // The smallest size the design system asks to check.
            app.Resize(900, 600);

            var finalGrade = variant.Format("Students_Grades_FinalGrade_Override_Format", "3", "2");
            app.WaitForText(Title);
            foreach (var text in new[] { finalGrade, variant.Format("Students_StudentPage_Average_Format", 2m.ToString("0.00", variant.FormatCulture)), Title })
            {
                Wait.Until($"'{text}' to lie within the list", () => IsWithinList(app, text));
            }

            app.Screenshot("student-grades-narrow");
        });

        async Task SeedAsync(string databasePath)
        {
            var book = await GradeBook.CreateAsync(databasePath);
            var date = book.FirstDay.AddDays(7);
            var classId = await book.AddClassAsync(SheetPlan.ClassName);
            var subjectId = await book.AddSubjectAsync(classId, Subject, "GW", (Category, 100));
            var assessmentId = await book.AddAssessmentAsync(subjectId, Category, Title, date);
            var studentId = await book.AddStudentAsync(classId, student.FirstName, SheetPlan.LastName, book.FirstDay);
            await book.AddGradeAsync(assessmentId, studentId, "2");
            await book.OverrideFinalGradeAsync(subjectId, studentId, "3");
        }
    }

    /// <summary>Whether the element with this name starts and ends inside the list of subjects.</summary>
    private static bool IsWithinList(AppSession app, string name)
    {
        var list = app.Element("Student.Grades.List");
        var element = list.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
        if (element is null)
        {
            return false;
        }

        var outer = list.Current.BoundingRectangle;
        var inner = element.Current.BoundingRectangle;
        return !inner.IsEmpty && inner.Left >= outer.Left && inner.Right <= outer.Right;
    }
}
