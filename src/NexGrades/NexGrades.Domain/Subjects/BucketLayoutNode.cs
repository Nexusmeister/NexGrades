namespace NexGrades.Domain.Subjects;

/// <summary>
/// What <see cref="BucketLayoutRules"/> needs to know about one category of a layout, whether it is a template of a
/// subject or a bucket of a class.
/// </summary>
/// <param name="Name">The name as typed, or <see langword="null"/>.</param>
/// <param name="Weight">The weight in percent, relative to the siblings.</param>
/// <param name="IsArchived">True when the category is archived.</param>
/// <param name="Children">The subcategories in display order, archived ones included.</param>
internal sealed record BucketLayoutNode(string? Name, decimal Weight, bool IsArchived, IReadOnlyList<BucketLayoutNode> Children);
