using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Grading;

/// <summary>
/// The tree of grade categories: builds it from rows that only know their parent's id, and lists it from top to
/// bottom. Every read that shows or averages categories goes through here, so they agree on the order, the paths
/// and on which categories take grades. See <c>docs/decisions/0005-nested-grade-categories-and-grade-levels.md</c>.
/// </summary>
public static class BucketTree
{
    /// <summary>
    /// The deepest level an active category may have; a top-level category has depth 1. Saving enforces it, reading
    /// does not, so that a deeper stored tree is still shown.
    /// </summary>
    public const int MaxDepth = 5;

    /// <summary>Separates the names in the path of a category, for example "Oral &gt; Poem".</summary>
    public const string PathSeparator = " > ";

    /// <summary>
    /// Builds the tree of <paramref name="nodes"/>. It knows nothing about archiving; the caller chooses the rows.
    /// A row whose parent is not among them counts as top level, so nothing is hidden.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="nodes">The rows, in any order.</param>
    /// <param name="id">The id of a row, unique among them.</param>
    /// <param name="parentId">The id of the parent of a row, or null for a top-level row.</param>
    /// <param name="order">The position of a row; siblings are ordered by it, then by id.</param>
    /// <param name="name">The name of a row, used for its path.</param>
    /// <returns>The top-level nodes.</returns>
    /// <exception cref="InvariantViolationException">
    /// Some rows cannot be reached from a top-level row, because their parents form a cycle. The message names their
    /// ids. The services cannot create a cycle, so this means a damaged database.
    /// </exception>
    public static IReadOnlyList<BucketTreeNode<T>> Build<T>(
        IEnumerable<T> nodes, Func<T, int> id, Func<T, int?> parentId, Func<T, int> order, Func<T, string> name)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(parentId);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(name);

        var rows = nodes.OrderBy(order).ThenBy(id).ToList();
        var ids = rows.Select(id).ToHashSet();
        var childRows = rows.ToLookup(r => parentId(r) is { } parent && ids.Contains(parent) ? parent : (int?)null);

        var roots = childRows[null].Select(r => new BucketTreeNode<T>(r, parent: null, name(r))).ToList();

        // Grown from the top with an explicit stack, so a very deep stored chain cannot overflow the call stack.
        var reached = new HashSet<int>();
        var pending = new Stack<BucketTreeNode<T>>(roots);
        while (pending.TryPop(out var node))
        {
            reached.Add(id(node.Item));
            foreach (var row in childRows[id(node.Item)])
            {
                var child = new BucketTreeNode<T>(row, node, node.Path + PathSeparator + name(row));
                node.Add(child);
                pending.Push(child);
            }
        }

        if (reached.Count != ids.Count)
        {
            throw new InvariantViolationException(
                "Grade categories cannot be reached from a top-level category, so their parents form a cycle: " +
                string.Join(", ", ids.Where(i => !reached.Contains(i)).Order()) + ".");
        }

        return roots;
    }

    /// <summary>Lists <paramref name="roots"/> and everything below them, a parent before its children.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="roots">The top-level nodes, as <see cref="Build"/> returns them.</param>
    /// <returns>All nodes, from top to bottom.</returns>
    public static IReadOnlyList<BucketTreeNode<T>> Flatten<T>(IEnumerable<BucketTreeNode<T>> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        var result = new List<BucketTreeNode<T>>();
        var pending = new Stack<BucketTreeNode<T>>(roots.Reverse());
        while (pending.TryPop(out var node))
        {
            result.Add(node);
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                pending.Push(node.Children[i]);
            }
        }

        return result;
    }
}
