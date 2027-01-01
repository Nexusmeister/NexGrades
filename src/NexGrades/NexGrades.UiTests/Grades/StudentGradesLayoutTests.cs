using System.Windows;
using System.Windows.Automation;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>The Grades tab of a student in a small window with the longest names the app accepts (#397).</summary>
public sealed class StudentGradesLayoutTests
{
    private const string Subject = "Gesellschaftswissenschaften und Wirtschaftskunde A";
    private const string Category = "Schriftliche Leistungsnachweise und Klassenarbeit";
    private const string Title =
        "Schriftliche Wiederholung zur Entstehung der europäischen Nationalstaaten im neunzehnten Jahrhundert";

    [UiTheory]
    [UiVariants]
    public Task LongTexts_AreNotCutOff_InASmallWindowAsync(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        var student = new SheetStudent("Anna", string.Empty);
        var date = default(DateOnly);

        return AppSession.RunSeededAsync("student-grades-narrow", variant, SeedAsync, app =>
        {
            new StudentGradesSteps(app).Open(student, Subject);

            // The smallest size the design system asks to check.
            app.Resize(900, 600);

            var finalGrade = variant.Format("Students_Grades_FinalGrade_Override_Format", "3", "2");
            var average = variant.Format("Students_StudentPage_Average_Format", 2m.ToString("0.00", variant.FormatCulture));
            var day = date.ToString("d", variant.FormatCulture);
            app.WaitForText(Title);

            // Waits until the window has stopped changing, so the bounds below are those of the small window.
            app.Screenshot("student-grades-narrow");

            var list = app.Element("Student.Grades.List").Current.BoundingRectangle;
            var subject = TextBounds(app, Subject);
            var category = TextBounds(app, Category);
            var title = TextBounds(app, Title);
            var problems = new List<string>();
            foreach (var (what, bounds) in new[] { ("final grade", TextBounds(app, finalGrade)), ("average", TextBounds(app, average)) })
            {
                // Beside the subject name with a gap, or below it. A cut-off value reaches back into the name.
                if (bounds.Right > list.Right || (bounds.Top < subject.Bottom && bounds.Left < subject.Right + 12))
                {
                    problems.Add($"{what} {bounds} is cut off beside the subject name {subject} in the list {list}");
                }
            }

            if (category.Right > list.Right || category.Right > TextBounds(app, variant.Text("Students_StudentPage_AddGrade")).Left)
            {
                problems.Add($"the category name {category} is cut off in the list {list}");
            }

            if (title.Right > list.Right || title.Height < 1.5 * TextBounds(app, day).Height)
            {
                problems.Add($"the title {title} does not wrap in the list {list}");
            }

            Assert.Empty(problems);
        });

        async Task SeedAsync(string databasePath)
        {
            var book = await GradeBook.CreateAsync(databasePath);
            date = book.FirstDay.AddDays(7);
            var classId = await book.AddClassAsync(SheetPlan.ClassName);
            var subjectId = await book.AddSubjectAsync(classId, Subject, "GW", (Category, 100));
            var assessmentId = await book.AddAssessmentAsync(subjectId, Category, Title, date);
            var studentId = await book.AddStudentAsync(classId, student.FirstName, SheetPlan.LastName, book.FirstDay);
            await book.AddGradeAsync(assessmentId, studentId, "2");
            await book.OverrideFinalGradeAsync(subjectId, studentId, "3");
        }
    }

    /// <summary>
    /// The bounds of the first text of the list with this name. Only texts: the entries of a subject and of a category
    /// carry the same names.
    /// </summary>
    private static Rect TextBounds(AppSession app, string name)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.NameProperty, name));
        return (Rect)Wait.Until<object>($"the text '{name}'", () =>
            app.Element("Student.Grades.List").FindFirst(TreeScope.Descendants, condition)?.Current.BoundingRectangle is { IsEmpty: false } bounds
                ? bounds
                : null);
    }
}
