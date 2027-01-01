using System.Globalization;
using NexGrades.App.Features.SchoolYears;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;

namespace NexGrades.App.Tests.Features.SchoolYears;

public class ClassChoiceRowTests
{
    private static ClassChoiceRow CreateRow(int carryOver) =>
        new(new ClassRolloverState(4711, "5A", ClassInstanceStatus.Active, carryOver, "6A", null, null, false));

    [Fact]
    public void Apply_RefreshesTheSuggestedGradeLevel_AndKeepsTheChoice()
    {
        var state = new ClassRolloverState(4711, "1/2", ClassInstanceStatus.Active, 0, "1/2", null, null, false, 2);
        var row = new ClassChoiceRow(state) { Choice = ClassYearEndChoice.RollForward };
        Assert.Equal(2, row.GradeLevelOverride);

        row.Apply(state with { SuggestedGradeLevelOverride = 3 });
        Assert.Equal(3, row.GradeLevelOverride);

        row.Apply(state with { SuggestedGradeLevelOverride = null });
        Assert.Null(row.GradeLevelOverride);
        Assert.Equal(ClassYearEndChoice.RollForward, row.Choice);
    }

    [Fact]
    public void Apply_KeepsTheGradeLevelTheTeacherChose()
    {
        var state = new ClassRolloverState(4711, "1/2", ClassInstanceStatus.Active, 0, "1/2", null, null, false, 2);
        var row = new ClassChoiceRow(state);

        row.SelectedGradeLevel = row.GradeLevelChoices.Single(o => o.Level == 4);
        row.Apply(state with { SuggestedGradeLevelOverride = 3 });

        Assert.Equal(4, row.GradeLevelOverride);
    }

    [Fact]
    public void Apply_KeepsAutomatic_WhenTheTeacherChoseIt()
    {
        var state = new ClassRolloverState(4711, "1/2", ClassInstanceStatus.Active, 0, "1/2", null, null, false, 2);
        var row = new ClassChoiceRow(state);

        row.SelectedGradeLevel = row.GradeLevelChoices[0];
        row.Apply(state);

        Assert.Null(row.GradeLevelOverride);
    }

    [Fact]
    public void NewName_ChangesTheAutomaticGradeLevel()
    {
        var row = CreateRow(0);
        Assert.Equal("Automatic (6)", row.SelectedGradeLevel!.Label);

        row.NewName = "7A";

        Assert.Equal("Automatic (7)", row.SelectedGradeLevel!.Label);
        Assert.Null(row.GradeLevelOverride);
    }

    [Fact]
    public void CarryOverText_UsesSingularWording_ForOneStudent()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            var text = CreateRow(1).CarryOverText;

            Assert.Contains("1", text, StringComparison.Ordinal);
            Assert.DoesNotContain("1 students", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void CarryOverText_UsesPluralWording_ForSeveralStudents()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            var text = CreateRow(3).CarryOverText;

            Assert.Contains("3 students", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static ClassChoiceRow CreateNamedRow(string oldName, string newName)
    {
        var row = new ClassChoiceRow(new ClassRolloverState(4711, oldName, ClassInstanceStatus.Active, 0, "6A", null, null, false))
        {
            NewName = newName
        };
        return row;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void IsNewNameValid_IsFalse_ForEmptyName(string newName)
    {
        Assert.False(CreateNamedRow("5A", newName).IsNewNameValid);
    }

    [Fact]
    public void IsNewNameValid_IsTrue_ForNameOfMaximumLength()
    {
        var row = CreateNamedRow("5A", new string('x', ClassService.MaxNameLength));

        Assert.True(row.IsNewNameValid);
    }

    [Fact]
    public void IsNewNameValid_IsFalse_ForNameOneOverMaximumLength()
    {
        var row = CreateNamedRow("5A", new string('x', ClassService.MaxNameLength + 1));

        Assert.False(row.IsNewNameValid);
    }

    [Fact]
    public void IsNewNameValid_IsTrue_ForUnchangedLegacyNameLongerThanMaximum()
    {
        var legacy = new string('y', ClassService.MaxNameLength + 5);
        var row = CreateNamedRow(legacy, legacy);

        Assert.True(row.IsNewNameValid);
    }

    private static string? MessageFor(string oldName, string newName, out bool hasMessage)
    {
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            var row = CreateNamedRow(oldName, newName);
            hasMessage = row.HasNewNameValidationMessage;
            return row.NewNameValidationMessage;
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void NewNameValidationMessage_IsNull_ForNameOfMaximumLength()
    {
        var message = MessageFor("5A", new string('x', ClassService.MaxNameLength), out var has);

        Assert.Null(message);
        Assert.False(has);
    }

    [Fact]
    public void NewNameValidationMessage_NamesTheLimit_ForNameOneOverMaximumLength()
    {
        var message = MessageFor("5A", new string('x', ClassService.MaxNameLength + 1), out var has);

        Assert.NotNull(message);
        Assert.Contains(ClassService.MaxNameLength.ToString(CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
        Assert.True(has);
    }

    [Fact]
    public void NewNameValidationMessage_IsNull_ForUnchangedLegacyNameLongerThanMaximum()
    {
        var legacy = new string('y', ClassService.MaxNameLength + 5);

        var message = MessageFor(legacy, legacy, out var has);

        Assert.Null(message);
        Assert.False(has);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void NewNameValidationMessage_IsNull_ForEmptyName(string newName)
    {
        var message = MessageFor("5A", newName, out var has);

        Assert.Null(message);
        Assert.False(has);
    }

    [Fact]
    public void NewName_RaisesValidationProperties_WhenChanged()
    {
        var row = CreateNamedRow("5A", "6A");
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        row.NewName = "7A";

        Assert.Contains(nameof(ClassChoiceRow.IsNewNameValid), raised);
        Assert.Contains(nameof(ClassChoiceRow.NewNameValidationMessage), raised);
        Assert.Contains(nameof(ClassChoiceRow.HasNewNameValidationMessage), raised);
    }
}
