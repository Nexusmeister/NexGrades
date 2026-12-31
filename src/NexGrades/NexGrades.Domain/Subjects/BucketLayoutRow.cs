namespace NexGrades.Domain.Subjects;

/// <summary>One category of a nested layout in the list from top to bottom, see <see cref="BucketLayoutRules.Flatten"/>.</summary>
/// <typeparam name="T">The type of the category.</typeparam>
/// <param name="Item">The category.</param>
/// <param name="ParentPosition">The position of the category it is in, or <see langword="null"/> for a top-level one.</param>
/// <param name="Depth">The level; 1 for a top-level category.</param>
internal readonly record struct BucketLayoutRow<T>(T Item, int? ParentPosition, int Depth);
