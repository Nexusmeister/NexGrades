using NexGrades.Domain.Grading;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// The rules that a subject's templates (<see cref="BucketTemplateLayout"/>) and a class's buckets
/// (<see cref="GradeBucketLayout"/>) share, for a tree of categories. A weight is relative to the siblings, so every
/// group of siblings has its own total.
/// </summary>
internal static class BucketLayoutRules
{
    /// <summary>
    /// Checks a layout and returns every finding: first those per row from top to bottom (name, weight, depth, archived
    /// parent), then the total of the top level, then the totals of the groups. An archived row keeps its weight
    /// unchecked and may lie deeper than <see cref="BucketTree.MaxDepth"/>.
    /// </summary>
    /// <param name="roots">The top-level categories in display order, archived ones included.</param>
    public static List<BucketTemplateIssue> Validate(IReadOnlyList<BucketLayoutNode> roots)
    {
        var rows = Flatten(roots, node => node.Children);
        var issues = new List<BucketTemplateIssue>();
        for (var position = 0; position < rows.Count; position++)
        {
            AddRowIssues(issues, rows, position);
        }

        if (roots.All(node => node.IsArchived))
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NoActiveTemplate));
        }
        else
        {
            AddTotalIssue(issues, roots, group: null);
        }

        for (var position = 0; position < rows.Count; position++)
        {
            // A category without an active child is not a group, so it has no total. An active child of an archived
            // category is a finding of its own.
            var node = rows[position].Item;
            if (!node.IsArchived && node.Children.Any(child => !child.IsArchived))
            {
                AddTotalIssue(issues, node.Children, position);
            }
        }

        return issues;
    }

    /// <summary>
    /// Lists a tree from top to bottom, a parent before its children. The index in the result is the position that a
    /// <see cref="BucketTemplateIssue"/> names, and plus one it is the sort order.
    /// </summary>
    /// <typeparam name="T">The type of the category.</typeparam>
    /// <param name="roots">The top-level categories.</param>
    /// <param name="children">The subcategories of a category, or <see langword="null"/> for none.</param>
    public static List<BucketLayoutRow<T>> Flatten<T>(IReadOnlyList<T> roots, Func<T, IReadOnlyList<T>?> children)
    {
        var rows = new List<BucketLayoutRow<T>>();
        AddLevel(roots, parentPosition: null, depth: 1);
        return rows;

        void AddLevel(IReadOnlyList<T> siblings, int? parentPosition, int depth)
        {
            foreach (var item in siblings)
            {
                var position = rows.Count;
                rows.Add(new BucketLayoutRow<T>(item, parentPosition, depth));
                if (children(item) is { } below)
                {
                    AddLevel(below, position, depth + 1);
                }
            }
        }
    }

    private static void AddRowIssues(List<BucketTemplateIssue> issues, List<BucketLayoutRow<BucketLayoutNode>> rows, int position)
    {
        var (node, parentPosition, depth) = rows[position];
        var nameLength = node.Name?.Trim().Length ?? 0;
        if (nameLength == 0)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameEmpty, position));
        }
        else if (nameLength > BucketTemplateLayout.MaxNameLength)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameTooLong, position));
        }

        if (node.IsArchived)
        {
            return;
        }

        if (node.Weight != decimal.Truncate(node.Weight))
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightNotWhole, position, node.Weight));
        }
        else if (node.Weight is < BucketTemplateLayout.MinWeight or > BucketTemplateLayout.MaxWeight)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightOutOfRange, position, node.Weight));
        }

        if (depth > BucketTree.MaxDepth)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.TooDeep, position));
        }

        if (parentPosition is { } parent && rows[parent].Item.IsArchived)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.ActiveUnderArchived, position));
        }
    }

    /// <summary>Reports the total of the active <paramref name="siblings"/> when it is not 100; <paramref name="group"/> is the position of their parent.</summary>
    private static void AddTotalIssue(List<BucketTemplateIssue> issues, IReadOnlyList<BucketLayoutNode> siblings, int? group)
    {
        var total = siblings.Where(node => !node.IsArchived).Sum(node => node.Weight);
        if (total != BucketTemplateLayout.RequiredWeightTotal)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, group, total));
        }
    }
}
