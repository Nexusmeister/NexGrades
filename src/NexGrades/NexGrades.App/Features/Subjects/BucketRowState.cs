namespace NexGrades.App.Features.Subjects;

/// <summary>What <see cref="BucketTreeEditor.Snapshot"/> compares of one row: everything a save would store.</summary>
/// <param name="Id">The stored category, or <see langword="null"/> for a new one.</param>
/// <param name="Parent">The position of the category it is in, or <see langword="null"/> for a top-level one.</param>
/// <param name="Name">The trimmed name.</param>
/// <param name="Weight">The trimmed weight text.</param>
/// <param name="IsArchived">Whether the category is archived.</param>
public sealed record BucketRowState(int? Id, int? Parent, string Name, string Weight, bool IsArchived);
