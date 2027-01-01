using NexGrades.Domain.Subjects;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// One layout of grade categories on the subject form: the default one, or the one of a grade level. It has its own
/// rows, so switching between layouts keeps what was typed.
/// </summary>
/// <param name="gradeLevel">The grade level, or <see langword="null"/> for the default layout.</param>
/// <param name="label">The text of its entry in the selector.</param>
/// <param name="editor">Its rows and their commands.</param>
public sealed class SubjectLayout(int? gradeLevel, string label, BucketTreeEditor editor)
{
    /// <summary>The grade level, or <see langword="null"/> for the default layout.</summary>
    public int? GradeLevel { get; } = gradeLevel;

    /// <summary>The text of its entry in the selector; also the item's automation name.</summary>
    public string Label { get; } = label;

    /// <summary>Its rows and their commands.</summary>
    public BucketTreeEditor Editor { get; } = editor;

    /// <summary>
    /// The stored templates of the grade level as loaded, archived ones included, or <see langword="null"/> when nothing
    /// is stored for it.
    /// </summary>
    public IReadOnlyList<BucketTemplateDetails>? Stored { get; init; }

    /// <summary>
    /// What is stored and in use, as the editor loaded it; <see langword="null"/> for a level without a layout in use.
    /// </summary>
    public IReadOnlyList<BucketRowState>? Baseline { get; init; }

    /// <summary>The rows as the layout came into the form; removing it asks when they were changed since.</summary>
    public required IReadOnlyList<BucketRowState> Opened { get; init; }

    /// <summary>True when the layout was removed before and was brought back in this edit.</summary>
    public bool IsRestored { get; init; }

    /// <summary>True when the teacher removed the layout in this edit. Its rows are kept, so that adding it brings them back.</summary>
    public bool IsRemoved { get; set; }
}
