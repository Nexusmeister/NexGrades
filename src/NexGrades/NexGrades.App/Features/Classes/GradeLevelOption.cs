using CommunityToolkit.Mvvm.ComponentModel;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// One entry of a grade level combo box. A class of it is not replaced when its text changes, so the selection stays.
/// </summary>
/// <param name="level">The grade level, or <see langword="null"/> to go by the class name.</param>
/// <param name="label">The text of the entry.</param>
public sealed partial class GradeLevelOption(int? level, string label) : ObservableObject
{
    /// <summary>The grade level, or <see langword="null"/> to go by the class name.</summary>
    public int? Level { get; } = level;

    /// <summary>The text shown and read by a screen reader; also the item's automation name.</summary>
    [ObservableProperty] private string _label = label;
}
