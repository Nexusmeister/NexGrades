namespace NexGrades.Domain.Grading;

/// <summary>One category in a tree built by <see cref="BucketTree.Build"/>.</summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class BucketTreeNode<T>
{
    private readonly List<BucketTreeNode<T>> _children = [];

    internal BucketTreeNode(T item, BucketTreeNode<T>? parent, string path)
    {
        Item = item;
        Parent = parent;
        Path = path;
        Depth = parent is null ? 1 : parent.Depth + 1;
    }

    /// <summary>The row of this category.</summary>
    public T Item { get; }

    /// <summary>The category this one is in, or null for a top-level one.</summary>
    public BucketTreeNode<T>? Parent { get; }

    /// <summary>The categories inside this one, in display order.</summary>
    public IReadOnlyList<BucketTreeNode<T>> Children => _children;

    /// <summary>The level of the category; 1 for a top-level one.</summary>
    public int Depth { get; }

    /// <summary>The names from the top level down to this category, separated by <see cref="BucketTree.PathSeparator"/>.</summary>
    public string Path { get; }

    /// <summary>
    /// True when the tree was given no row below this one. Built from active rows, that means "no active
    /// subcategory": only such a category takes grades.
    /// </summary>
    public bool IsLeaf => _children.Count == 0;

    internal void Add(BucketTreeNode<T> child) => _children.Add(child);
}
