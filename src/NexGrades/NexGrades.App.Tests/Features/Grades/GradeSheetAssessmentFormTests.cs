using System.Windows.Controls;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Domain.Grading;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// The assessment forms of the grade sheet on the real page. The category's combo box takes part in the binding, and
/// it drops its selection when its items are replaced, which a view model on its own does not show (issue #384).
/// </summary>
[Collection(NavigationParametersState.Name)]
public class GradeSheetAssessmentFormTests
{
    [Fact]
    public void AddAssessment_KeepsTheChosenCategory_ForTheNextAssessment() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync();
        var category = CategoryBox(host);
        Assert.Equal("Written", Chosen(category));
        category.SelectedItem = category.Items.Cast<GradeSheetBucket>().Single(b => b.Name == "Oral");

        await AddAsync(host, "Quiz 1");

        Assert.Equal("Oral", Chosen(category));
        Assert.Equal("Oral", host.ViewModel.NewAssessmentBucket?.Name);

        await AddAsync(host, "Quiz 2");

        Assert.Equal("Oral", host.SheetColumn("Quiz 1").BucketName);
        Assert.Equal("Oral", host.SheetColumn("Quiz 2").BucketName);
    });

    [Fact]
    public void ShowVoidedGrades_KeepsTheChosenCategory() => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync();
        var category = CategoryBox(host);
        category.SelectedItem = category.Items.Cast<GradeSheetBucket>().Single(b => b.Name == "Oral");

        host.ViewModel.ShowVoidedGrades = true;
        await GradeSheetPageHost.PumpAsync();

        Assert.Equal("Oral", Chosen(category));
        Assert.Equal("Oral", host.ViewModel.NewAssessmentBucket?.Name);
    });

    [Theory]
    [InlineData(GradeSheetPageHost.First, false)]
    [InlineData(GradeSheetPageHost.Second, true)]
    public void VoidAssessment_ClosesTheEditForm_OnlyOfTheVoidedAssessment(string voided, bool staysOpen) => SharedStaThread.RunPumped(async () =>
    {
        using var host = await OpenAsync();
        host.ViewModel.BeginEditAssessmentCommand.Execute(host.SheetColumn(GradeSheetPageHost.First));
        Assert.True(host.ViewModel.IsEditingAssessment);

        await host.ViewModel.VoidAssessmentCommand.ExecuteAsync(host.SheetColumn(voided));

        Assert.Equal(staysOpen, host.ViewModel.IsEditingAssessment);
        Assert.Equal(staysOpen, host.ViewModel.SaveAssessmentEditCommand.CanExecute(null));
    });

    private static Task<GradeSheetPageHost> OpenAsync() =>
        GradeSheetPageHost.OpenAsync(FakeContentDialogService.Create(ContentDialogResult.Primary).Service);

    private static async Task AddAsync(GradeSheetPageHost host, string title)
    {
        host.ViewModel.NewAssessmentTitle = title;

        // The form offers today, which lies outside the seeded school year.
        host.ViewModel.NewAssessmentDate = new DateTime(2025, 9, 20);
        await host.ViewModel.AddAssessmentCommand.ExecuteAsync(null);
        await GradeSheetPageHost.PumpAsync();
        Assert.DoesNotContain("Error", host.Snackbar.Titles);
    }

    private static string? Chosen(ComboBox category) => (category.SelectedItem as GradeSheetBucket)?.Name;

    private static ComboBox CategoryBox(GradeSheetPageHost host) => host.Find<ComboBox>("GradeSheet.AddAssessment.Category");
}
