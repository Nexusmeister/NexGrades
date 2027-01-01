using System.Windows.Automation.Peers;
using System.Windows.Controls;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// What the grade sheet does with typed input that is not saved yet: the assessment forms and the grade details
/// (issue #385), and the list of assessments a screen reader sees (issue #388).
/// </summary>
[Collection(NavigationParametersState.Name)]
public class GradeSheetUnsavedInputTests
{
    private const string Typed = "Typed title";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CanLeaveAsync_Asks_WhenANewAssessmentTitleIsTyped(bool discard) => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(discard ? ContentDialogResult.Primary : ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.Find<Wpf.Ui.Controls.TextBox>("GradeSheet.AddAssessment.Title").Text = Typed;

        Assert.Equal(discard, await host.ViewModel.CanLeaveAsync());

        Assert.Equal(1, fake.Shown);
        Assert.Equal(Typed, host.ViewModel.NewAssessmentTitle);
    });

    [Theory]
    [InlineData(Typed, 0)]
    [InlineData(GradeSheetPageHost.First, 1)]
    public void CanLeaveAsync_Asks_WhenAnAssessmentIsChanged(string title, int daysLater) => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        host.ViewModel.EditAssessmentTitle = title;
        host.ViewModel.EditAssessmentDate = host.ViewModel.EditAssessmentDate!.Value.AddDays(daysLater);

        Assert.False(await host.ViewModel.CanLeaveAsync());

        Assert.Equal(1, fake.Shown);
    });

    [Fact]
    public void CanLeaveAsync_DoesNotAsk_WhenNothingIsTypedIntoTheForms() => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.NewAssessmentBucket = host.ViewModel.Buckets[1];
        host.ViewModel.NewAssessmentDate = new DateTime(2025, 9, 20);
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        Assert.True(await host.ViewModel.CanLeaveAsync());

        // Cancel throws the typed title away on purpose.
        host.ViewModel.EditAssessmentTitle = Typed;
        host.ViewModel.CancelEditAssessmentCommand.Execute(null);
        Assert.True(await host.ViewModel.CanLeaveAsync());

        Assert.Equal(0, fake.Shown);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BeginEditAssessment_AsksBeforeATypedTitleIsReplaced(bool discard) => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(discard ? ContentDialogResult.Primary : ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        host.ViewModel.EditAssessmentTitle = Typed;

        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.Second));
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal(1, fake.Shown);
        Assert.Equal(discard ? GradeSheetPageHost.Second : GradeSheetPageHost.First, host.ViewModel.EditingAssessment!.AssessmentTitle);
        Assert.Equal(discard ? GradeSheetPageHost.Second : Typed, host.ViewModel.EditAssessmentTitle);
    });

    [Fact]
    public void BeginEditAssessment_DoesNotAsk_WhenNothingIsTyped_OrTheSameFormIsOpen() => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.Second));
        Assert.Equal(GradeSheetPageHost.Second, host.ViewModel.EditAssessmentTitle);

        host.ViewModel.EditAssessmentTitle = Typed;
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.Second));

        Assert.Equal(Typed, host.ViewModel.EditAssessmentTitle);
        Assert.Equal(0, fake.Shown);
    });

    [Fact]
    public void Reloading_KeepsTheTypedTitles_WithoutAsking() => SharedStaThread.RunPumped(async () =>
    {
        // A reload replaces the cells, not the forms, so the forms are no reason to ask.
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.NewAssessmentTitle = Typed;
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        host.ViewModel.EditAssessmentTitle = Typed;

        host.ViewModel.ShowVoidedGrades = true;
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal(0, fake.Shown);
        Assert.True(host.ViewModel.ShowVoidedGrades);
        Assert.Equal(Typed, host.ViewModel.NewAssessmentTitle);
        Assert.Equal(Typed, host.ViewModel.EditAssessmentTitle);
        Assert.True(host.ViewModel.IsEditingAssessment);
    });

    [Theory]
    [InlineData(GradeSheetPageHost.First, true)]
    [InlineData(GradeSheetPageHost.Second, false)]
    public void VoidAssessment_MentionsUnsavedInput_WhenItsOwnFormIsChanged(string voided, bool mentions) => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        host.ViewModel.EditAssessmentTitle = Typed;

        await host.ViewModel.VoidAssessmentCommand.ExecuteAsync(host.SheetColumn(voided));

        var key = mentions ? "Grades_Assessment_Void_Confirm_MessageUnsaved" : "Grades_Assessment_Void_Confirm_Message";
        Assert.Equal(TextResources.Text(key), Assert.Single(fake.Dialogs).Content);
        Assert.Equal(Typed, host.ViewModel.EditAssessmentTitle);
    });

    [Theory]
    [InlineData(0, GradeSheetPageHost.First)]
    [InlineData(0, GradeSheetPageHost.Second)]
    [InlineData(1, GradeSheetPageHost.First)]
    public void EnteringAGrade_KeepsTheDetailsTypedForIt(int nextRow, string nextAssessment) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);

        // The details appear with the selection.
        await GradeSheetPageHost.PumpAsync();
        host.Find<Wpf.Ui.Controls.TextBox>("GradeSheet.Detail.Label").Text = "Typed label";
        host.Find<Wpf.Ui.Controls.TextBox>("GradeSheet.Detail.Comment").Text = "Typed comment";
        host.ViewModel.DetailDate = new DateTime(2025, 9, 17);

        await host.TypeAsync(0, GradeSheetPageHost.First, "3");
        host.SelectCell(nextRow, nextAssessment);
        Assert.True(host.ViewModel.CommitPendingInput!());
        host.SelectCell(0, GradeSheetPageHost.First);
        await GradeSheetPageHost.PumpAsync();

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Equal(3.0m, grade.Value);
        Assert.Equal("Typed label", grade.Label);
        Assert.Equal("Typed comment", grade.Comment);
        Assert.Equal(new DateOnly(2025, 9, 17), grade.RecordedOn);
        Assert.Equal("Typed label", host.ViewModel.DetailLabel);
        Assert.False(host.ViewModel.IsDetailDirty);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Fact]
    public void EnteringAGrade_LeavesTheDetailsAlone_WhenNoneAreTyped() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailLabel = "Saved label";
        await host.ViewModel.SaveDetailCommand.ExecuteAsync(null);

        // Typed for the first cell, then dropped by selecting another one; it must not reach that cell's grade.
        host.ViewModel.DetailLabel = "Dropped label";
        await host.TypeAsync(1, GradeSheetPageHost.First, "4");
        await host.PressEnterAsync();
        await host.TypeAsync(0, GradeSheetPageHost.First, "3");
        await host.PressEnterAsync();

        var grades = await host.LoadGradesAsync();
        Assert.Equal(["Saved label", null], grades.Select(g => g.Label));
        Assert.Equal([3.0m, 4.0m], grades.Select(g => g.Value));
    });

    [Theory]
    [InlineData("2")]
    [InlineData(null)]
    public void EnteringTheSameGrade_SavesTheDetailsTypedForIt(string? typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailComment = "Typed comment";

        await host.TypeAsync(0, GradeSheetPageHost.First, typed ?? host.Cell(0, GradeSheetPageHost.First).Text);
        await host.PressEnterAsync();

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Equal(2.0m, grade.Value);
        Assert.Equal("Typed comment", grade.Comment);
        Assert.NotSame(host.Cell(0, GradeSheetPageHost.First), host.ViewModel.SelectedCell);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("3", 3.0)]
    [InlineData("2", 2.0)]
    public void EnteringAnInvalidGrade_KeepsTheTypedDetails_UntilItIsCorrected(string corrected, double value) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailComment = "Typed comment";

        await host.TypeAsync(0, GradeSheetPageHost.First, "7");
        await host.PressEnterAsync();
        Assert.Null(Assert.Single(await host.LoadGradesAsync()).Comment);
        Assert.True(host.Cell(0, GradeSheetPageHost.First).HasError);
        Assert.Equal(string.Empty, host.ViewModel.DetailComment);

        host.SelectCell(0, GradeSheetPageHost.First);
        Assert.Equal("Typed comment", host.ViewModel.DetailComment);
        await host.TypeAsync(0, GradeSheetPageHost.First, corrected);
        await host.PressEnterAsync();

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Equal((decimal)value, grade.Value);
        Assert.Equal("Typed comment", grade.Comment);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("3")]
    [InlineData("2")]
    public void RefusedGrade_KeepsTheTypedDetails_UntilTheyAreCorrected(string typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailComment = "Typed comment";
        host.ViewModel.DetailDate = new DateTime(2026, 9, 1);

        await host.TypeAsync(0, GradeSheetPageHost.First, typed);
        await host.PressEnterAsync();
        Assert.Equal(2.0m, Assert.Single(await host.LoadGradesAsync()).Value);
        Assert.True(host.Cell(0, GradeSheetPageHost.First).HasError);

        // Both texts name the date of the details; clearing the cell, which would void the grade, is not suggested.
        Assert.Equal(
            TextResources.Text("Grades_Cell_DetailDateRefused_Description"), host.Cell(0, GradeSheetPageHost.First).Description);
        Assert.Contains(
            TextResources.Text(typed == "2" ? "Grades_Detail_Save_Failed" : "Grades_Cell_Save_DetailDateFailed"), host.Snackbar.Messages);

        host.SelectCell(0, GradeSheetPageHost.First);
        Assert.Equal("Typed comment", host.ViewModel.DetailComment);
        Assert.Equal(new DateTime(2026, 9, 1), host.ViewModel.DetailDate);

        // Only the details of an unchanged grade can be saved on their own.
        host.ViewModel.DetailDate = new DateTime(2025, 9, 17);
        Assert.Equal(typed == "2", host.ViewModel.SaveDetailCommand.CanExecute(null));
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);
        await host.PressEnterAsync();

        var grade = Assert.Single(await host.LoadGradesAsync());
        Assert.Equal(typed, host.DisplayedText(0, GradeSheetPageHost.First));
        Assert.Equal("Typed comment", grade.Comment);
        Assert.Equal(new DateOnly(2025, 9, 17), grade.RecordedOn);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("3")]
    [InlineData("2")]
    [InlineData("")]
    public void RefusedGrade_KeepsTheTypedDetails_InAClosedYear(string typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailComment = "Typed comment";
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);
        await host.CloseYearAsync();

        await host.PressEnterAsync();
        host.SelectCell(1, GradeSheetPageHost.Second);
        host.SelectCell(0, GradeSheetPageHost.First);

        Assert.Equal("Typed comment", host.ViewModel.DetailComment);
        Assert.True(host.ViewModel.HasUnsavedInput);
        Assert.Null(Assert.Single(await host.LoadGradesAsync()).Comment);
    });

    [Theory]
    [InlineData("7")]
    [InlineData("3")]
    public void CellDescription_DoesNotBlameTheDate_WhenSomethingElseIsWrong(string typed) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailDate = new DateTime(2026, 9, 1);
        await host.TypeAsync(0, GradeSheetPageHost.First, "3");
        await host.PressEnterAsync();

        // A text that is no grade, or a year closed meanwhile, is a new reason.
        await host.TypeAsync(0, GradeSheetPageHost.First, typed);
        if (typed == "3")
        {
            host.ViewModel.DetailDate = new DateTime(2025, 9, 17);
            await host.CloseYearAsync();
        }

        await host.PressEnterAsync();

        var cell = host.Cell(0, GradeSheetPageHost.First);
        Assert.True(cell.HasError);
        Assert.Equal(TextResources.Text("Grades_Cell_Error_Description"), cell.Description);
    });

    [Fact]
    public void VoidGrade_AsksOnce_WhenTheMarkedCellHoldsTypedDetails() => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.Primary);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        host.ViewModel.ShowVoidedGrades = true;
        await GradeSheetPageHost.PumpAsync();
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailComment = "Typed comment";
        await host.TypeAsync(0, GradeSheetPageHost.First, "7");
        await host.PressEnterAsync();
        host.SelectCell(0, GradeSheetPageHost.First);

        await host.ViewModel.VoidGradeCommand.ExecuteAsync(null);
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal(1, fake.Shown);
        Assert.True(host.Cell(0, GradeSheetPageHost.First).IsVoidedGrade);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Fact]
    public void DiscardDetail_DropsTheDetailsOfARefusedGrade_AndItsMark() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        host.SelectCell(0, GradeSheetPageHost.First);
        host.ViewModel.DetailDate = new DateTime(2026, 9, 1);
        await host.TypeAsync(0, GradeSheetPageHost.First, "2");
        await host.PressEnterAsync();
        host.SelectCell(0, GradeSheetPageHost.First);

        host.ViewModel.DiscardDetailCommand.Execute(null);

        Assert.Equal(new DateTime(2025, 9, 15), host.ViewModel.DetailDate);
        Assert.False(host.Cell(0, GradeSheetPageHost.First).HasError);
        Assert.False(host.ViewModel.HasUnsavedInput);
    });

    [Theory]
    [InlineData("Add", false)]
    [InlineData("Edit", false)]
    [InlineData("Restore", false)]
    [InlineData("Add", true)]
    [InlineData("Edit", true)]
    [InlineData("Restore", true)]
    public void AssessmentCommand_AsksAgain_OnlyAboutNewerInput(string command, bool typeMore) => SharedStaThread.RunPumped(async () =>
    {
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.Primary);
        using var host = await GradeSheetPageHost.OpenAsync(dialogs);
        var viewModel = host.ViewModel;
        if (command == "Restore")
        {
            viewModel.ShowVoidedGrades = true;
            await viewModel.VoidAssessmentCommand.ExecuteAsync(host.SheetColumn(GradeSheetPageHost.Second));
            await GradeSheetPageHost.PumpAsync();
        }

        viewModel.NewAssessmentTitle = "Quiz";
        viewModel.NewAssessmentDate = new DateTime(2025, 9, 20);
        viewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        await host.TypeAsync(1, GradeSheetPageHost.First, "7");
        await host.PressEnterAsync();
        host.SelectCell(0, GradeSheetPageHost.First);
        viewModel.DetailComment = "Typed comment";
        var rows = viewModel.Rows;
        var invalid = host.Cell(1, GradeSheetPageHost.First);

        // The second question, if there is one, is declined.
        var asked = 0;
        fake.Responder = _ =>
        {
            if (++asked > 1)
            {
                return ContentDialogResult.None;
            }

            if (typeMore)
            {
                invalid.Text = "8";
            }

            return ContentDialogResult.Primary;
        };

        await (command switch
        {
            "Add" => viewModel.AddAssessmentCommand.ExecuteAsync(null),
            "Edit" => viewModel.SaveAssessmentEditCommand.ExecuteAsync(null),
            _ => viewModel.RestoreAssessmentCommand.ExecuteAsync(host.SheetColumn(GradeSheetPageHost.Second)),
        });
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal(typeMore ? 2 : 1, asked);
        Assert.Equal(typeMore, ReferenceEquals(rows, viewModel.Rows));
        Assert.Equal(typeMore ? "8" : string.Empty, host.Cell(1, GradeSheetPageHost.First).Text);
    });

    [Fact]
    public void AssessmentList_HasOneNamedEntryPerAssessment() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.None).Service);
        var list = host.Find<ItemsControl>("GradeSheet.Assessments");

        var entries = UIElementAutomationPeer.CreatePeerForElement(list).GetChildren();

        Assert.Equal(
            [host.SheetColumn(GradeSheetPageHost.First).AutomationName, host.SheetColumn(GradeSheetPageHost.Second).AutomationName],
            entries.Select(e => e.GetName()));
    });
}
