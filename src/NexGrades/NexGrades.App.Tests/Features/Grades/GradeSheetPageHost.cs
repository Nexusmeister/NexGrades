using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Grades;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Grades;
using Wpf.Ui;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Features.Grades;

/// <summary>
/// The real grade sheet page in a window, on a migrated database with one class, two students and two assessments.
/// It edits cells through the real <see cref="DataGrid"/>, because how the grid commits an edit matters here.
/// Use it inside <see cref="SharedStaThread.RunPumped"/>.
/// </summary>
internal sealed class GradeSheetPageHost : IDisposable
{
    /// <summary>The titles of the seeded assessments, in column order; both are in the category "Written".</summary>
    public const string First = "Test 1";

    /// <summary>The title of the second seeded assessment.</summary>
    public const string Second = "Test 2";

    /// <summary>Stands for the final grade column wherever an assessment title is asked for.</summary>
    public const string FinalGrade = "Final grade";

    private readonly LockTestEnvironment _env;
    private readonly Window _window;

    private GradeSheetPageHost(LockTestEnvironment env, GradeSheetPage page)
    {
        _env = env;
        Page = page;
        Grid = (DataGrid)page.FindName("SheetGrid");
        _window = new Window { Content = page, Width = 1200, Height = 1000, ShowInTaskbar = false };
    }

    public GradeSheetPage Page { get; }

    public GradeSheetViewModel ViewModel => Page.ViewModel;

    public DataGrid Grid { get; }

    public FakeSnackbar Snackbar => _env.FakeSnackbar;

    /// <summary>Seeds the database, shows the page and loads the sheet, the way a navigation does.</summary>
    public static async Task<GradeSheetPageHost> OpenAsync(IContentDialogService dialogs)
    {
        EnsureApplicationResources();

        var env = new LockTestEnvironment(new DateTime(2025, 10, 1, 10, 0, 0));
        var subjectInstanceId = await SeedAsync(env);

        // With the interceptor of the app, so a closed year refuses a write.
        var factory = new LockTestEnvironment.GatedFactory(
            new DbContextOptionsBuilder<AppDbContext>(env.Options).AddInterceptors(new ClosedYearAuditInterceptor(env.Clock)).Options);
        var viewModel = new GradeSheetViewModel(
            FakeNavigationService.Create(),
            env.Snackbar,
            new GradeSheetService(factory, env.Clock),
            new GradeService(factory, env.Clock),
            new AssessmentService(factory, env.Clock),
            dialogs,
            new YearLockViewModelFactory(
                env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            NullLogger<GradeSheetViewModel>.Instance);

        var host = new GradeSheetPageHost(env, new GradeSheetPage(viewModel));
        host._window.Show();

        var navigatedTo = typeof(GradeSheetViewModel).GetMethod(
            "OnNavigatedToAsync", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(object)])!;
        await (Task)navigatedTo.Invoke(viewModel, [subjectInstanceId])!;
        await PumpAsync();
        return host;
    }

    /// <summary>Finds a control of the page by its automation id.</summary>
    public T Find<T>(string automationId)
        where T : FrameworkElement =>
        Descendants(Page).OfType<T>().Single(e => AutomationProperties.GetAutomationId(e) == automationId);

    public GradeSheetRow Row(int index) => ViewModel.Rows[index];

    public GradeCellViewModel Cell(int rowIndex, string assessmentTitle) =>
        Row(rowIndex).Cells[SheetColumn(assessmentTitle).CellIndex];

    public GradeSheetColumn SheetColumn(string assessmentTitle) =>
        ViewModel.Columns.Single(c => assessmentTitle == FinalGrade
            ? c.IsFinalGrade
            : c.AssessmentId is not null && c.AssessmentTitle == assessmentTitle);

    public DataGridColumn GridColumn(string assessmentTitle) =>
        Grid.Columns.Single(c => ReferenceEquals(c.Header, SheetColumn(assessmentTitle)));

    /// <summary>The text that the grid shows for a cell that is not being edited.</summary>
    public string DisplayedText(int rowIndex, string assessmentTitle) =>
        Assert.IsType<System.Windows.Controls.TextBlock>(GridColumn(assessmentTitle).GetCellContent(Row(rowIndex))).Text;

    /// <summary>Goes to a cell, opens its editor (F2) and replaces its text, without committing it.</summary>
    public async Task TypeAsync(int rowIndex, string assessmentTitle, string text)
    {
        SelectCell(rowIndex, assessmentTitle);
        Assert.True(Grid.BeginEdit());
        await PumpAsync();
        var editor = Assert.IsType<TextBox>(GridColumn(assessmentTitle).GetCellContent(Row(rowIndex)), exactMatch: false);
        editor.Text = text;
    }

    public void SelectCell(int rowIndex, string assessmentTitle)
    {
        var column = GridColumn(assessmentTitle);
        Grid.ScrollIntoView(Row(rowIndex), column);
        Grid.UpdateLayout();
        Grid.CurrentCell = new DataGridCellInfo(Row(rowIndex), column);
    }

    public Task PressEnterAsync() => PressAsync(Key.Enter);

    public async Task PressAsync(Key key)
    {
        var source = PresentationSource.FromVisual(Grid)!;
        Grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        await PumpAsync();
    }

    /// <summary>Lets the dispatcher finish layout, data binding and the continuations that are due.</summary>
    public static async Task PumpAsync() => await Dispatcher.Yield(DispatcherPriority.Background);

    public async Task<List<Grade>> LoadGradesAsync()
    {
        await using var context = new AppDbContext(_env.Options);
        return await context.Grades.AsNoTracking().Include(g => g.Assessment).OrderBy(g => g.Id).ToListAsync();
    }

    public async Task<List<FinalGrade>> LoadFinalGradesAsync()
    {
        await using var context = new AppDbContext(_env.Options);
        return await context.FinalGrades.AsNoTracking().ToListAsync();
    }

    /// <summary>Closes the school year behind the page's back, as another app instance would.</summary>
    public async Task CloseYearAsync()
    {
        await using var context = new AppDbContext(_env.Options);
        var year = await context.SchoolYears.SingleAsync();
        year.Status = SchoolYearStatus.Closed;
        year.ClosedOn = _env.Clock.Now;
        await context.SaveChangesAsync();
    }

    public void Dispose()
    {
        _window.Close();
        _env.Dispose();
    }

    /// <summary>The first student has a 2 in "Test 1"; no other cell has a grade.</summary>
    private static async Task<int> SeedAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var subjectInstance = new SubjectInstance
        {
            ClassInstance = classInstance,
            Subject = new Subject { Name = "Testkunde", ShortCode = "TK" },
        };
        var written = new GradeBucket { SubjectInstance = subjectInstance, Name = "Written", Weight = 60m, SortOrder = 1 };
        var oral = new GradeBucket { SubjectInstance = subjectInstance, Name = "Oral", Weight = 40m, SortOrder = 2 };
        var day = new DateOnly(2025, 9, 15);
        var first = new Assessment { GradeBucket = written, Title = First, Date = day };
        var second = new Assessment { GradeBucket = written, Title = Second, Date = day.AddDays(1) };
        var alpha = new Student { FirstName = "Test", LastName = "Alpha" };
        var beta = new Student { FirstName = "Test", LastName = "Beta" };
        var joined = new DateTime(2025, 8, 1);
        context.AddRange(
            classInstance,
            oral,
            first,
            second,
            new Enrollment { Student = alpha, ClassInstance = classInstance, JoinedOn = joined },
            new Enrollment { Student = beta, ClassInstance = classInstance, JoinedOn = joined },
            new Grade { GradeBucket = written, Assessment = first, Student = alpha, Value = 2.0m, RecordedOn = day });
        await context.SaveChangesAsync();
        return subjectInstance.Id;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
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
}
