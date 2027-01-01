using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Grades;
using NexGrades.App.Features.SchoolYears;
using NexGrades.App.Features.Students;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Grading;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Composition;

/// <summary>
/// Asserts what UI Automation reports for the items of the plain <c>ItemsControl</c> lists. An item container there
/// is a bare <c>ContentPresenter</c>, so a missing <c>ItemContainerStyle</c> makes UI Automation fall back to the
/// item's <c>ToString()</c>, which for a record is a dump such as <c>SubjectInstanceRow { ... }</c>. The names are
/// read from the real <see cref="ItemAutomationPeer"/> children of the control's automation peer, the way a screen
/// reader sees them, with the shared item container styles of <c>Styles.xaml</c>.
/// </summary>
[Collection(SharedTelemetryState.Name)]
public class ItemsControlAutomationNameTests
{
    private const string NameStyle = "Ng.ItemsControlItem.AutomationName";
    private const string LabelStyle = "Ng.ItemsControlItem.Label";

    public static TheoryData<string> Lists =>
    [
        "ClassPage.Subjects",
        "BucketPages.Buckets",
        "BucketPages.NestedBuckets",
        "BucketPages.ArchivedBuckets",
        "GradeSheet.Assessments",
        "StudentPage.Subjects",
        "StudentPage.Buckets",
        "StudentPage.Grades",
        "StudentPage.GradesVoided",
        "SelectItemsDialog",
        "SchoolYearPage.Classes",
        "SchoolYearPage.ReadinessItems",
        "SchoolYearPage.ClosedYears",
    ];

    [Theory]
    [MemberData(nameof(Lists))]
    public void ItemsControl_ReportsReadableName_ThroughUiAutomation(string list)
    {
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();
            var (styleKey, items, expected) = Create(list);
            var styles = new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/DesignSystem/Styles.xaml") };

            // An empty item template and a bare ItemsPresenter template keep the realized tree free of other
            // automation peers, so the control's children are exactly the item peers.
            var control = new ItemsControl
            {
                ItemContainerStyle = (Style)styles[styleKey]!,
                ItemsSource = items,
                ItemTemplate = (DataTemplate)XamlReader.Parse(
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border/></DataTemplate>"),
                Template = (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ItemsControl'><ItemsPresenter/></ControlTemplate>"),
            };
            control.Measure(new Size(800, 600));
            control.Arrange(new Rect(0, 0, 800, 600));
            control.UpdateLayout();

            var peer = UIElementAutomationPeer.CreatePeerForElement(control);
            Assert.NotNull(peer);
            var children = peer.GetChildren();
            Assert.True(children is not null, $"{peer.GetType().Name} reports no children");
            Assert.Equal(items.Count, children.Count);

            for (var i = 0; i < items.Count; i++)
            {
                Assert.IsAssignableFrom<ItemAutomationPeer>(children[i]);
                var name = children[i].GetName();
                var item = items[i];

                Assert.False(string.IsNullOrWhiteSpace(name));
                Assert.Contains(expected[i], name, StringComparison.Ordinal);
                Assert.DoesNotContain("{ ", name, StringComparison.Ordinal);
                Assert.DoesNotContain("Row", name, StringComparison.Ordinal);
                Assert.NotEqual(item.GetType().FullName, name);
                Assert.NotEqual(item.ToString(), name);
            }
        });
    }

    private static (string StyleKey, IList<object> Items, string[] Expected) Create(string list)
    {
        var date = new DateOnly(2026, 1, 15);
        var assessment = new GradeSheetAssessment(1, "Synthetic test", date, null);
        StudentGradeEntry Grade(DateTime? voidedOn) => new(1, 1, 1, "Synthetic test", 2m, "2", date, null, null, voidedOn, false);
        var bucket = new StudentBucketGrades(1, "Written", 50m, [assessment], 2m, [Grade(null)]);
        var subject = new StudentSubjectGrades(1, "Synthetic subject", false, [bucket], 2m, null);
        var namedBucketRow = new BucketTemplateRow { Id = 1, Name = "Written", WeightText = "50", Number = 1 };
        var blankBucketRow = new BucketTemplateRow { Id = 2, Name = string.Empty, WeightText = "50", Number = 2 };
        var archivedBucketRow = new BucketTemplateRow { Id = 3, Name = "Archived", WeightText = "0", IsArchived = true };
        var voidedOn = new DateTime(2026, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        var classState = new ClassRolloverState(1, "5A", ClassInstanceStatus.Active, 20, "6A", null, null, false);

        return list switch
        {
            "ClassPage.Subjects" => (NameStyle, [new SubjectInstanceRow(1, "Synthetic subject", true)], ["Synthetic subject"]),
            "BucketPages.Buckets" => (NameStyle, [namedBucketRow, blankBucketRow], ["Written", "2"]),
            "BucketPages.NestedBuckets" => (NameStyle, [new BucketTemplateRow { Name = "Poem", Parent = namedBucketRow, IsInNestedLayout = true }], ["Written > Poem, level 2"]),
            "BucketPages.ArchivedBuckets" => (NameStyle, [archivedBucketRow], ["Archived"]),
            "GradeSheet.Assessments" => (NameStyle, [new GradeSheetColumn { Kind = GradeSheetColumnKind.Assessment, Header = "Synthetic test", SubHeader = "15.01.2026" }], ["Synthetic test"]),
            "StudentPage.Subjects" => (NameStyle, [new StudentSubjectRow(subject)], ["Synthetic subject"]),
            "StudentPage.Buckets" => (NameStyle, [new StudentBucketRow(bucket, false)], ["Written"]),
            "StudentPage.Grades" => (NameStyle, [new StudentGradeRow(Grade(null), false)], ["Synthetic test"]),
            "StudentPage.GradesVoided" => (NameStyle, [new StudentGradeRow(Grade(voidedOn), false)], ["voided"]),
            "SelectItemsDialog" => (NameStyle, [new SelectableItem(1, "Synthetic choice")], ["Synthetic choice"]),
            "SchoolYearPage.Classes" => (NameStyle, [new ClassChoiceRow(classState)], ["5A"]),
            "SchoolYearPage.ReadinessItems" => (NameStyle, [new ReadinessItemRow("Synthetic finding", ReadinessLinkTarget.Class, 1)], ["Synthetic finding"]),
            "SchoolYearPage.ClosedYears" => (LabelStyle, [new ClosedYearLabelStub("2024/25")], ["2024/25"]),
            _ => throw new ArgumentOutOfRangeException(nameof(list)),
        };
    }

    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ThemesDictionary());
        application.Resources.MergedDictionaries.Add(new ControlsDictionary());
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
    }

    // Stands in for the closed-year row view model, which needs the year lock services; only its Label matters.
    private sealed record ClosedYearLabelStub(string Label);
}
