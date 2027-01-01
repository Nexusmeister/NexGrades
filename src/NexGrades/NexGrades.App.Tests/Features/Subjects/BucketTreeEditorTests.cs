using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>Tests how the rows of a nested layout are changed, checked and turned into the drafts that are saved.</summary>
public class BucketTreeEditorTests
{
    private static GradeBucketDetails Bucket(int id, string name, decimal weight, params GradeBucketDetails[] children) =>
        new(id, name, weight, IsArchived: false, HasGradeRecords: false, children);

    /// <summary>Written 60; Oral 40 with Poem 75 and Talk 25.</summary>
    private static BucketTreeEditor CreateNested() => Create(
        Bucket(1, "Written", 60m),
        Bucket(2, "Oral", 40m, Bucket(3, "Poem", 75m), Bucket(4, "Talk", 25m)));

    private static BucketTreeEditor Create(params GradeBucketDetails[] buckets)
    {
        var editor = new BucketTreeEditor { IsWritable = true };
        editor.Load(buckets);
        return editor;
    }

    private static BucketTemplateRow Row(BucketTreeEditor editor, string path) =>
        editor.Rows.Concat(editor.ArchivedRows).Single(r => string.Equals(r.Path, path, StringComparison.Ordinal));

    /// <summary>The active rows as the page shows them: name, weight and level.</summary>
    private static List<(string Name, string Weight, int Depth)> Shown(BucketTreeEditor editor) =>
        [.. editor.Rows.Select(r => (r.Name, r.WeightText, r.Depth))];

    /// <summary>The drafts as indented lines, such as "2 Oral 40" and "- 3 Poem 75 archived".</summary>
    private static List<string> Saved(BucketTreeEditor editor)
    {
        var lines = new List<string>();
        Append(editor.TryBuildDrafts()!, 0);
        return lines;

        void Append(IReadOnlyList<GradeBucketDraft> drafts, int level)
        {
            foreach (var draft in drafts)
            {
                lines.Add($"{new string('-', level)}{draft.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "new"} {draft.Name} {draft.Weight:0}{(draft.IsArchived ? " archived" : string.Empty)}");
                Append(draft.Children ?? [], level + 1);
            }
        }
    }

    // Loading

    [Fact]
    public void Load_ListsACategoryBeforeItsSubcategories_WithLevelPathAndNumber()
    {
        var editor = CreateNested();

        Assert.Equal(
            [("Written", 1, 1), ("Oral", 1, 2), ("Oral > Poem", 2, 3), ("Oral > Talk", 2, 4)],
            editor.Rows.Select(r => (r.Path, r.Depth, r.Number)));
        Assert.True(editor.IsNested);
        Assert.False(editor.HasIssue);
        Assert.Equal(["1 Written 60", "2 Oral 40", "-3 Poem 75", "-4 Talk 25"], Saved(editor));
    }

    [Fact]
    public void Load_KeepsAFlatLayoutFlat_WithoutLevelsInTheNames()
    {
        var editor = Create(Bucket(1, "Written", 60m), Bucket(2, "Oral", 40m));

        Assert.False(editor.IsNested);
        Assert.All(editor.Rows, r => Assert.False(r.IsInNestedLayout));
        Assert.All(editor.Rows, r => Assert.False(r.IsGroup));
        Assert.All(editor.Rows, r => Assert.Equal(0, r.Indent.Left));
        Assert.Equal(["Written", "Oral"], editor.Rows.Select(r => r.AutomationName));
        Assert.Equal("Weight of grade category 2", editor.Rows[1].WeightAutomationName);
    }

    [Fact]
    public void AutomationNames_TellAlikeSubcategoriesApart()
    {
        var editor = Create(
            Bucket(1, "Written", 60m, Bucket(3, "Test", 100m)),
            Bucket(2, "Oral", 40m, Bucket(4, "Test", 100m)));

        var names = editor.Rows
            .SelectMany(r => new[]
            {
                r.AutomationName, r.NameAutomationName, r.WeightAutomationName, r.AddSubcategoryAutomationName,
                r.MoveUpAutomationName, r.MoveDownAutomationName, r.ArchiveAutomationName,
            })
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("Oral > Test, level 2", editor.Rows[3].AutomationName);
    }

    // Adding

    [Fact]
    public void AddSubcategory_AddsAnEmptyChildAtTheEndOfTheGroup()
    {
        var editor = CreateNested();

        editor.AddSubcategoryCommand.Execute(Row(editor, "Oral"));
        editor.AddCommand.Execute(null);

        Assert.Equal(
            [("Written", "60", 1), ("Oral", "40", 1), ("Poem", "75", 2), ("Talk", "25", 2), ("", "", 2), ("", "", 1)],
            Shown(editor));
        Assert.Null(Row(editor, "Oral").Hint);
    }

    [Fact]
    public void AddSubcategory_DividesACategoryWithGrades_AndKeepsItAsFirstChild()
    {
        var editor = Create(Bucket(1, "Written", 60m), Bucket(2, "Oral", 40m) with { HasGradeRecords = true });
        var oral = editor.Rows[1];

        editor.AddSubcategoryCommand.Execute(oral);

        Assert.Equal([("Written", "60", 1), ("Oral", "40", 1), ("Oral", "100", 2), ("", "", 2)], Shown(editor));
        Assert.Same(oral, editor.Rows[2]);
        Assert.Null(editor.Rows[1].Id);
        Assert.True(oral.HasHint);
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_Divided_Hint"), oral.Hint);

        // The teacher fills in the second one and gives both a weight; the category with the grades keeps its id.
        editor.Rows[3].Name = "Poem";
        editor.Rows[3].WeightText = "25";
        oral.WeightText = "75";
        Assert.False(editor.HasIssue);
        Assert.Equal(["1 Written 60", "new Oral 40", "-2 Oral 75", "-new Poem 25"], Saved(editor));
    }

    [Fact]
    public void AddSubcategory_IsDisabled_OnTheDeepestLevel()
    {
        var editor = Create(Bucket(1, "A", 100m, Bucket(2, "B", 100m, Bucket(3, "C", 100m, Bucket(4, "D", 100m, Bucket(5, "E", 100m))))));

        Assert.True(editor.AddSubcategoryCommand.CanExecute(editor.Rows[3]));
        Assert.False(editor.AddSubcategoryCommand.CanExecute(editor.Rows[4]));
        Assert.NotEqual(editor.Rows[3].AddSubcategoryToolTip, editor.Rows[4].AddSubcategoryToolTip);
    }

    // Removing a level

    [Fact]
    public void RemoveLevel_UndoesADivision_BeforeItWasSaved()
    {
        var editor = Create(Bucket(1, "Written", 60m), Bucket(2, "Oral", 40m) with { HasGradeRecords = true });
        var before = editor.Snapshot();
        editor.AddSubcategoryCommand.Execute(editor.Rows[1]);
        Assert.False(editor.RemoveLevelCommand.CanExecute(editor.Rows[1]));

        editor.ArchiveCommand.Execute(editor.Rows[3]);
        Assert.True(editor.Rows[1].HasSingleSubcategory);
        editor.RemoveLevelCommand.Execute(editor.Rows[1]);

        Assert.Equal(before, editor.Snapshot());
        Assert.False(editor.Rows[1].HasHint);
        Assert.False(editor.HasArchivedRows);
    }

    [Fact]
    public void RemoveLevel_ArchivesASavedGroup_AndGivesItsWeightToTheChild()
    {
        var editor = Create(
            Bucket(1, "Written", 60m),
            Bucket(2, "Oral", 40m, Bucket(3, "Lessons", 100m, Bucket(4, "Poem", 100m))));
        Row(editor, "Oral").WeightText = "45";
        Row(editor, "Written").WeightText = "55";

        editor.RemoveLevelCommand.Execute(Row(editor, "Oral"));

        Assert.Equal([("Written", "55", 1), ("Lessons", "45", 1), ("Poem", "100", 2)], Shown(editor));
        Assert.Equal(["1 Written 55", "3 Lessons 45", "-4 Poem 100", "2 Oral 40 archived"], Saved(editor));
        Assert.False(editor.HasIssue);
    }

    [Fact]
    public void RemoveLevel_DropsANewGroup_AndKeepsItsSubcategory()
    {
        var editor = Create(Bucket(1, "Written", 100m));
        editor.AddCommand.Execute(null);
        var group = editor.Rows[1];
        group.Name = "Oral";
        group.WeightText = "40";
        editor.AddSubcategoryCommand.Execute(group);
        editor.Rows[2].Name = "Poem";

        editor.RemoveLevelCommand.Execute(group);

        Assert.Equal([("Written", "100", 1), ("Poem", "40", 1)], Shown(editor));
        Assert.DoesNotContain(group, editor.Rows);
        Assert.Empty(editor.ArchivedRows);
    }

    [Fact]
    public void RemoveLevel_IsDisabled_ForAGroupWithGradesOfItsOwn()
    {
        var editor = Create(Bucket(1, "Oral", 100m, Bucket(2, "Poem", 100m)) with { HasGradeRecords = true });

        Assert.True(editor.Rows[0].HasSingleSubcategory);
        Assert.False(editor.RemoveLevelCommand.CanExecute(editor.Rows[0]));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_RemoveLevel_HasRecords_Tooltip"), editor.Rows[0].RemoveLevelToolTip);

        // Its subcategories stay editable.
        Assert.True(editor.AddSubcategoryCommand.CanExecute(editor.Rows[0]));
        editor.AddSubcategoryCommand.Execute(editor.Rows[0]);
        Assert.Equal([1, 2, 2], editor.Rows.Select(r => r.Depth));
    }

    // Moving

    [Fact]
    public void Move_ChangesPlacesAmongSiblingsOnly_AndTakesTheSubcategoriesAlong()
    {
        var editor = Create(
            Bucket(1, "Written", 50m, Bucket(5, "Test", 50m), Bucket(6, "Essay", 50m)),
            Bucket(2, "Oral", 30m, Bucket(3, "Poem", 75m), Bucket(4, "Talk", 25m)),
            Bucket(7, "Project", 20m));
        Assert.False(editor.MoveUpCommand.CanExecute(Row(editor, "Oral > Poem")));
        Assert.False(editor.MoveDownCommand.CanExecute(Row(editor, "Oral > Talk")));
        Assert.False(editor.MoveDownCommand.CanExecute(Row(editor, "Project")));

        editor.MoveUpCommand.Execute(Row(editor, "Oral"));
        Assert.Equal(["Oral", "Poem", "Talk", "Written", "Test", "Essay", "Project"], editor.Rows.Select(r => r.Name));

        editor.MoveDownCommand.Execute(Row(editor, "Oral"));
        Assert.Equal(["Written", "Test", "Essay", "Oral", "Poem", "Talk", "Project"], editor.Rows.Select(r => r.Name));

        editor.MoveDownCommand.Execute(Row(editor, "Written > Test"));
        Assert.Equal(["Written", "Essay", "Test", "Oral", "Poem", "Talk", "Project"], editor.Rows.Select(r => r.Name));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], editor.Rows.Select(r => r.Number));
    }

    // Archiving and restoring

    [Fact]
    public void Archive_TakesTheSubcategoriesAlong_AndRestoreBringsThemBack()
    {
        var editor = CreateNested();

        editor.ArchiveCommand.Execute(Row(editor, "Oral"));

        Assert.Equal(["Written"], editor.Rows.Select(r => r.Path));
        Assert.Equal(["Oral", "Oral > Poem", "Oral > Talk"], editor.ArchivedRows.Select(r => r.Path));
        Assert.Equal(["1 Written 60", "2 Oral 40 archived", "-3 Poem 75 archived", "-4 Talk 25 archived"], Saved(editor));
        Assert.False(editor.RestoreCommand.CanExecute(Row(editor, "Oral > Poem")));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_Restore_ParentArchived_Tooltip"), Row(editor, "Oral > Poem").RestoreToolTip);

        editor.RestoreCommand.Execute(Row(editor, "Oral"));

        Assert.Equal([("Written", "60", 1), ("Oral", "40", 1), ("Poem", "75", 2), ("Talk", "25", 2)], Shown(editor));
        Assert.Empty(editor.ArchivedRows);
    }

    [Fact]
    public void Archive_SaysThatTheGroupsOwnGradesCountAgain_WhenItsLastSubcategoryGoes()
    {
        var editor = Create(
            Bucket(1, "Written", 60m),
            Bucket(2, "Oral", 40m, Bucket(3, "Poem", 75m), Bucket(4, "Talk", 25m)) with { HasGradeRecords = true });
        var oral = Row(editor, "Oral");

        editor.ArchiveCommand.Execute(Row(editor, "Oral > Talk"));
        Assert.False(oral.HasHint);
        editor.ArchiveCommand.Execute(Row(editor, "Oral > Poem"));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_GradesCountAgain_Hint"), oral.Hint);

        // It can be undone before the save.
        editor.RestoreCommand.Execute(Row(editor, "Oral > Poem"));
        Assert.False(oral.HasHint);
        Assert.Equal(["Written", "Oral", "Oral > Poem"], editor.Rows.Select(r => r.Path));
    }

    [Fact]
    public void Archive_SaysNothingAboutGrades_WhenTheGroupHasNone()
    {
        var editor = Create(Bucket(1, "Written", 60m), Bucket(2, "Oral", 40m, Bucket(3, "Poem", 100m)));

        editor.ArchiveCommand.Execute(Row(editor, "Oral > Poem"));

        Assert.False(Row(editor, "Oral").HasHint);
    }

    [Fact]
    public void Archive_IsDisabled_WhenASubcategoryHasGrades()
    {
        var editor = Create(
            Bucket(1, "Written", 60m),
            Bucket(2, "Oral", 40m, Bucket(3, "Poem", 75m) with { HasGradeRecords = true }, Bucket(4, "Talk", 25m)));

        Assert.False(editor.ArchiveCommand.CanExecute(Row(editor, "Oral")));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_Archive_SubcategoryHasRecords_Tooltip"), Row(editor, "Oral").ArchiveToolTip);
        Assert.False(editor.ArchiveCommand.CanExecute(Row(editor, "Oral > Poem")));
        Assert.True(editor.ArchiveCommand.CanExecute(Row(editor, "Oral > Talk")));
    }

    [Fact]
    public void Archive_IsDisabled_ForTheLastTopLevelCategory_ButNotForItsSubcategories()
    {
        var editor = Create(Bucket(1, "Oral", 100m, Bucket(2, "Poem", 100m)));

        Assert.False(editor.ArchiveCommand.CanExecute(editor.Rows[0]));
        Assert.True(editor.ArchiveCommand.CanExecute(editor.Rows[1]));
    }

    [Fact]
    public void Archive_IsDisabled_WhileASavedSubcategoryHasNoName()
    {
        var editor = CreateNested();

        Row(editor, "Oral > Poem").Name = " ";

        Assert.False(editor.ArchiveCommand.CanExecute(Row(editor, "Oral")));
    }

    [Theory]
    [InlineData(true, new[] { "Written", "Oral", "Poem" })]
    [InlineData(false, new[] { "Written", "Oral" })]
    public void Restore_BringsBackOnlyWhatWasArchivedTogether(bool archivedWithParent, string[] expected)
    {
        var poem = Bucket(3, "Poem", 100m) with { IsArchived = true, ArchivedWithParent = archivedWithParent };
        var editor = Create(Bucket(1, "Written", 100m), Bucket(2, "Oral", 40m, poem) with { IsArchived = true });

        editor.RestoreCommand.Execute(Row(editor, "Oral"));

        Assert.Equal(expected, editor.Rows.Select(r => r.Name));
        Assert.Equal(archivedWithParent ? 0 : 1, editor.ArchivedRows.Count);
    }

    [Fact]
    public void Restore_LeavesASubcategoryArchived_ThatWasArchivedBeforeThisEdit()
    {
        var old = Bucket(4, "Talk", 25m) with { IsArchived = true };
        var editor = Create(Bucket(1, "Written", 60m), Bucket(2, "Oral", 40m, Bucket(3, "Poem", 100m), old));

        editor.ArchiveCommand.Execute(Row(editor, "Oral"));
        editor.RestoreCommand.Execute(Row(editor, "Oral"));

        Assert.Equal(["Written", "Oral", "Oral > Poem"], editor.Rows.Select(r => r.Path));
        Assert.Equal(["Oral > Talk"], editor.ArchivedRows.Select(r => r.Path));
    }

    [Fact]
    public void Restore_IsDisabled_WhenTheParentHasGradesAndNoSubcategory()
    {
        var poem = Bucket(2, "Poem", 100m) with { IsArchived = true };
        var editor = Create(Bucket(1, "Oral", 100m, poem) with { HasGradeRecords = true });

        Assert.False(editor.RestoreCommand.CanExecute(editor.ArchivedRows[0]));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_Restore_ParentHasRecords_Tooltip"), editor.ArchivedRows[0].RestoreToolTip);
    }

    [Fact]
    public void Restore_IsDisabled_WhenARestoredRowWouldBeTooDeep()
    {
        var nested = Bucket(6, "F", 100m) with { IsArchived = true, ArchivedWithParent = true };
        var tooDeep = Bucket(5, "E", 100m, nested) with { IsArchived = true };
        var editor = Create(Bucket(1, "A", 100m, Bucket(2, "B", 100m, Bucket(3, "C", 100m, Bucket(4, "D", 100m, tooDeep)))));

        Assert.False(editor.RestoreCommand.CanExecute(editor.ArchivedRows[0]));
        Assert.Equal(TextResources.Text("Subjects_DetailPage_Templates_Restore_TooDeep_Tooltip"), editor.ArchivedRows[0].RestoreToolTip);
        Assert.Equal(BucketTree.MaxDepth, editor.ArchivedRows[0].Depth);
    }

    // The live check

    [Fact]
    public void GroupTotal_IsShownForGroupsOnly_AndFollowsTheWeights()
    {
        var editor = CreateNested();

        Row(editor, "Oral > Talk").WeightText = "20";

        Assert.Equal("Subcategories: 95%", Row(editor, "Oral").GroupTotalText);
        Assert.Null(Row(editor, "Written").GroupTotalText);
        Assert.Equal("The weights of the subcategories of grade category 2 add up to 95%. They must add up to exactly 100%.", editor.IssueText);
    }

    [Fact]
    public void IssueText_NamesTheNumberTheRowShows_WhenArchivedRowsAreListedApart()
    {
        // In the drafts the archived subcategory comes before Project, on the page it is listed last.
        var old = Bucket(4, "Talk", 25m) with { IsArchived = true };
        var editor = Create(Bucket(2, "Oral", 40m, Bucket(3, "Poem", 100m), old), Bucket(1, "Project", 60m));

        Row(editor, "Project").Name = string.Empty;

        Assert.Equal(3, editor.Rows[2].Number);
        Assert.Equal("Enter a name for grade category 3.", editor.IssueText);
    }

    [Fact]
    public void IssueText_IsAboutDuplicates_OnlyWithinOneGroup()
    {
        var editor = CreateNested();

        Row(editor, "Oral > Poem").Name = "Written";
        Assert.False(editor.HasIssue);

        editor.Rows[3].Name = "Written";
        Assert.Equal("Grade category 4 has the same name as another grade category.", editor.IssueText);
    }

    [Fact]
    public void TryBuildDrafts_ReturnsNull_WhileAWeightIsNoNumber()
    {
        var editor = CreateNested();

        Row(editor, "Oral > Talk").WeightText = "x";

        Assert.Null(editor.TryBuildDrafts());
        Assert.Equal("Enter the weight of grade category 4 as a whole number from 1 to 100.", editor.IssueText);
    }

    // State

    [Fact]
    public void Name_ChangesThePathOfEveryRowBelow()
    {
        var editor = CreateNested();
        var raised = new List<string?>();
        editor.Rows[2].PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        editor.Rows[1].Name = "Speaking";

        Assert.Equal("Speaking > Poem", editor.Rows[2].Path);
        Assert.Contains(nameof(BucketTemplateRow.AutomationName), raised);
        Assert.Contains(nameof(BucketTemplateRow.WeightAutomationName), raised);
    }

    [Fact]
    public void Snapshot_Differs_WhenOnlyTheLevelOfACategoryChanged()
    {
        var nested = Create(Bucket(1, "Oral", 100m, Bucket(2, "Poem", 100m)));
        var flat = Create(Bucket(1, "Oral", 100m), Bucket(2, "Poem", 100m));

        Assert.NotEqual(nested.Snapshot(), flat.Snapshot());
        Assert.Equal(nested.Snapshot(), Create(Bucket(1, "Oral", 100m, Bucket(2, "Poem", 100m))).Snapshot());
    }

    [Fact]
    public void IsWritable_DisablesEveryCommand_AndKeepsTheTypedInput()
    {
        var editor = Create(
            Bucket(1, "Written", 60m),
            Bucket(2, "Oral", 40m, Bucket(3, "Poem", 100m)),
            Bucket(5, "Old", 40m) with { IsArchived = true });
        editor.AddSubcategoryCommand.Execute(Row(editor, "Oral"));
        editor.Rows[3].Name = "Typed";
        var before = editor.Snapshot();

        editor.IsWritable = false;

        Assert.True(editor.IsReadOnly);
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.All(editor.Rows.Concat(editor.ArchivedRows), r =>
        {
            Assert.False(editor.AddSubcategoryCommand.CanExecute(r));
            Assert.False(editor.RemoveLevelCommand.CanExecute(r));
            Assert.False(editor.MoveUpCommand.CanExecute(r));
            Assert.False(editor.MoveDownCommand.CanExecute(r));
            Assert.False(editor.ArchiveCommand.CanExecute(r));
            Assert.False(editor.RestoreCommand.CanExecute(r));
        });

        editor.IsWritable = true;

        Assert.Equal(before, editor.Snapshot());
        Assert.True(editor.ArchiveCommand.CanExecute(editor.Rows[3]));
        Assert.True(editor.RestoreCommand.CanExecute(editor.ArchivedRows[0]));
    }

    [Fact]
    public void Restore_PutsASubcategoryBackInItsOwnGroup_WhenAnotherCategoryFollows()
    {
        var editor = Create(
            Bucket(2, "Oral", 40m, Bucket(3, "Poem", 75m), Bucket(4, "Talk", 25m)),
            Bucket(1, "Written", 60m));
        editor.ArchiveCommand.Execute(Row(editor, "Oral > Talk"));

        editor.RestoreCommand.Execute(editor.ArchivedRows[0]);

        Assert.Equal(["Oral", "Oral > Poem", "Oral > Talk", "Written"], editor.Rows.Select(r => r.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RemoveLevel_IsDisabled_WhileTheSavedGroupHasNoName(string name)
    {
        var editor = Create(Bucket(1, "Oral", 100m, Bucket(2, "Poem", 100m)));

        editor.Rows[0].Name = name;

        Assert.False(editor.RemoveLevelCommand.CanExecute(editor.Rows[0]));
        editor.Rows[0].Name = "Oral";
        Assert.True(editor.RemoveLevelCommand.CanExecute(editor.Rows[0]));
    }

    // Templates of a subject

    private static BucketTreeEditor CreateTemplates(params BucketTemplateDetails[] templates)
    {
        var editor = new BucketTreeEditor(editsTemplates: true) { IsWritable = true };
        editor.LoadTemplates(templates);
        return editor;
    }

    [Fact]
    public void LoadTemplates_ShowsTheTree_AndAllowsEqualNames()
    {
        var editor = CreateTemplates(
            new BucketTemplateDetails(1, "Oral", 100m, false,
                [new BucketTemplateDetails(2, "Test", 50m, false), new BucketTemplateDetails(3, "Test", 50m, false)]));

        Assert.Equal([("Oral", "100", 1), ("Test", "50", 2), ("Test", "50", 2)], Shown(editor));
        Assert.False(editor.HasIssue);
        var drafts = Assert.Single(editor.TryBuildTemplateDrafts()!);
        Assert.Equal([2, 3], drafts.Children!.Select(d => d.Id!.Value));
    }

    [Fact]
    public void LoadTemplates_RestoresASubtreeThatWasArchivedTogether()
    {
        var editor = CreateTemplates(
            new BucketTemplateDetails(1, "Written", 100m, false),
            new BucketTemplateDetails(2, "Oral", 40m, true,
                [
                    new BucketTemplateDetails(3, "Poem", 100m, true, ArchivedWithParent: true),
                    new BucketTemplateDetails(4, "Talk", 100m, true),
                ]));

        editor.RestoreCommand.Execute(editor.ArchivedRows[0]);

        Assert.Equal(["Written", "Oral", "Oral > Poem"], editor.Rows.Select(r => r.Path));
        Assert.Equal(["Oral > Talk"], editor.ArchivedRows.Select(r => r.Path));
    }
}
