using System.Globalization;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Grades;
using NexGrades.App.Features.Students;
using NexGrades.App.Features.Subjects;
using NexGrades.Data.Entities;
using NexGrades.Domain.Grading;

namespace NexGrades.App.Tests.Features;

/// <summary>
/// Checks the screen reader names of the list rows: exact text in English and German, no record dump, and the
/// fallbacks. The suite is pinned to en-US, so the German tests switch the culture themselves and restore it.
/// </summary>
public class AutomationNameTests
{
    private static void InGerman(Action body)
    {
        var ui = CultureInfo.CurrentUICulture;
        var format = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            body();
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
            CultureInfo.CurrentCulture = format;
        }
    }

    private static void AssertNoRecordDump(string name)
    {
        Assert.DoesNotContain('{', name);
        Assert.DoesNotContain('}', name);
        Assert.DoesNotContain("Id =", name, StringComparison.Ordinal);
        Assert.DoesNotContain("Id=", name, StringComparison.Ordinal);
    }

    private static StudentGradeEntry Entry() =>
        new(1, 10, null, null, 2.3m, "2-", new DateOnly(2025, 9, 15), null, null, null, false);

    private static NoteRow Note(string text) => new(1, text, null, "9/3/2025 10:00 AM", null, false, null);

    [Fact]
    public void ClassRow_NamesTheClassAndCohort_ForEnglish()
    {
        var row = new ClassRow(7, "5A", "Cohort 2025", 24, ClassInstanceStatus.Active);

        Assert.Equal("5A, cohort Cohort 2025", row.AutomationName);
        AssertNoRecordDump(row.AutomationName);
    }

    [Fact]
    public void ClassRow_NamesTheClassAndCohort_ForGerman() => InGerman(() =>
    {
        var row = new ClassRow(7, "5A", "Jahrgang 2025", 24, ClassInstanceStatus.Active);

        Assert.Equal("5A, Klassenverband Jahrgang 2025", row.AutomationName);
    });

    [Fact]
    public void ClassStudentRow_NamesTheStudentAndPeriod_ForEnglish()
    {
        var row = new ClassStudentRow(3, "Schmidt, Anna", "since 9/1/2025", new DateTime(2025, 9, 1), new DateTime(2026, 7, 31));

        Assert.Equal("Schmidt, Anna, enrollment since 9/1/2025", row.AutomationName);
        Assert.Equal("Change the joined date of Schmidt, Anna", row.EditJoinedOnAutomationName);
        AssertNoRecordDump(row.AutomationName);
        AssertNoRecordDump(row.EditJoinedOnAutomationName);
    }

    [Fact]
    public void ClassStudentRow_NamesTheStudentAndPeriod_ForGerman() => InGerman(() =>
    {
        var row = new ClassStudentRow(3, "Schmidt, Anna", "seit 01.09.2025", new DateTime(2025, 9, 1), new DateTime(2026, 7, 31));

        Assert.Equal("Schmidt, Anna, Einschreibung seit 01.09.2025", row.AutomationName);
        Assert.Equal("Eintrittsdatum von Schmidt, Anna ändern", row.EditJoinedOnAutomationName);
    });

    [Fact]
    public void StudentRow_NamesLastFirstAndClass_ForEnglish()
    {
        var row = new StudentRow(1, "Anna", "Schmidt", "5A");

        Assert.Equal("Schmidt, Anna, class 5A", row.AutomationName);
        AssertNoRecordDump(row.AutomationName);
    }

    [Fact]
    public void StudentRow_NamesLastFirstAndClass_ForGerman() => InGerman(() =>
    {
        var row = new StudentRow(1, "Anna", "Schmidt", "5A");

        Assert.Equal("Schmidt, Anna, Klasse 5A", row.AutomationName);
    });

    [Fact]
    public void StudentRow_NamesOnlyTheStudent_WithoutAClass()
    {
        var row = new StudentRow(1, "Anna", "Schmidt", string.Empty);

        Assert.Equal("Schmidt, Anna", row.AutomationName);
    }

    [Fact]
    public void NoteRow_NamesTheCreationTimeAndText_ForEnglish()
    {
        var row = Note("Talked to the parents");

        Assert.Equal("Note from 9/3/2025 10:00 AM: Talked to the parents", row.AutomationName);
        AssertNoRecordDump(row.AutomationName);
    }

    [Fact]
    public void NoteRow_NamesTheCreationTimeAndText_ForGerman() => InGerman(() =>
    {
        var row = new NoteRow(1, "Elterngespräch geführt", null, "03.09.2025 10:00", null, false, null);

        Assert.Equal("Notiz vom 03.09.2025 10:00: Elterngespräch geführt", row.AutomationName);
    });

    [Fact]
    public void NoteRow_KeepsTheFullText_ForTextOfExactlySixtyCharacters()
    {
        var text = new string('a', 60);

        Assert.Equal($"Note from 9/3/2025 10:00 AM: {text}", Note(text).AutomationName);
    }

    [Fact]
    public void NoteRow_TruncatesTheText_ForTextLongerThanSixtyCharacters()
    {
        var row = Note(new string('a', 61));

        Assert.Equal($"Note from 9/3/2025 10:00 AM: {new string('a', 60)}…", row.AutomationName);
    }

    [Fact]
    public void NoteRow_DropsTrailingSpaceBeforeTheEllipsis_WhenTheCutEndsInASpace()
    {
        var row = Note(new string('a', 59) + " " + new string('b', 10));

        Assert.Equal($"Note from 9/3/2025 10:00 AM: {new string('a', 59)}…", row.AutomationName);
    }

    [Fact]
    public void NoteRow_NamesTheCreationTimeOnly_ForEmptyText()
    {
        Assert.Equal("Note from 9/3/2025 10:00 AM: ", Note(string.Empty).AutomationName);
    }

    [Fact]
    public void GradeSheetColumn_NamesTitleAndDate_ForAnAssessmentInEnglish()
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Test 1", SubHeader = "9/3/2025" };

        Assert.Equal("Test 1, 9/3/2025", column.AutomationName);
        AssertNoRecordDump(column.AutomationName);
    }

    [Fact]
    public void GradeSheetColumn_NamesTitleAndDate_ForAnAssessmentInGerman() => InGerman(() =>
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Klassenarbeit 1", SubHeader = "03.09.2025" };

        Assert.Equal("Klassenarbeit 1, vom 03.09.2025", column.AutomationName);
    });

    [Fact]
    public void GradeSheetColumn_NamesTheHeaderOnly_ForAnAssessmentWithoutADate()
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Test 1" };

        Assert.Equal("Test 1", column.AutomationName);
    }

    [Fact]
    public void GradeSheetColumn_NamesTheHeaderOnly_ForANonAssessmentColumn()
    {
        var column = new GradeSheetColumn { Kind = GradeSheetColumnKind.FinalGrade, Header = "Final grade", SubHeader = "ignored" };

        Assert.Equal("Final grade", column.AutomationName);
    }

    [Fact]
    public void GradeSheetRow_NamesTheStudent()
    {
        var student = new GradeSheetStudent(
            StudentId: 1,
            FirstName: "Ada",
            LastName: "Lovelace",
            JoinedOn: new DateOnly(2025, 8, 1),
            LeftOn: null,
            IsExempt: false,
            Cells: [],
            UnassignedGrades: [],
            BucketAverages: new Dictionary<int, decimal?>(),
            SubjectAverage: null,
            FinalGradeOverride: null);
        var row = new GradeSheetRow(student, [], isWritable: true, textCommitted: _ => { }, finalGradeCommitted: _ => { });

        Assert.Equal(row.StudentName, row.AutomationName);
        Assert.Contains("Lovelace", row.AutomationName, StringComparison.Ordinal);
        AssertNoRecordDump(row.AutomationName);
    }

    [Fact]
    public void SubjectRow_NamesTheSubject()
    {
        var row = new SubjectRow(4, "Mathematics", "MA");

        Assert.Equal("Mathematics", row.AutomationName);
    }

    [Fact]
    public void StudentSubjectRow_NamesTheSubject()
    {
        var subject = new StudentSubjectGrades(5, "Mathematics", false, [], null, null);

        Assert.Equal("Mathematics", new StudentSubjectRow(subject).AutomationName);
    }

    [Fact]
    public void StudentBucketRow_NamesTheBucket()
    {
        var bucket = new StudentBucketGrades(10, "Written tests", 50m, [], null, [Entry()]);

        Assert.Equal("Written tests", new StudentBucketRow(bucket, false).AutomationName);
    }
}
