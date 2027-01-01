using System.Collections.ObjectModel;
using System.Globalization;
using NexGrades.App.Localization;
using NexGrades.Domain.Classes;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// The choices of a class's grade level: "Automatic", which says the level read from the class name, and the levels
/// themselves. The class page and the school year page offer the same ones.
/// </summary>
public static class GradeLevelOptions
{
    /// <summary>Builds the choices for a class with this name; the first one is "Automatic".</summary>
    /// <param name="className">The class name.</param>
    public static ObservableCollection<GradeLevelOption> Create(string className)
    {
        var options = new ObservableCollection<GradeLevelOption>
        {
            new(null, AutomaticLabel(className)),
        };
        for (var level = GradeLevels.Min; level <= GradeLevels.Max; level++)
        {
            options.Add(new GradeLevelOption(level, level.ToString(TextResources.FormatCulture)));
        }

        return options;
    }

    /// <summary>The choice for <paramref name="level"/>; "Automatic" for none and for one out of range.</summary>
    /// <param name="options">The choices from <see cref="Create"/>.</param>
    /// <param name="level">The stored level.</param>
    public static GradeLevelOption Find(IReadOnlyList<GradeLevelOption> options, int? level)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.FirstOrDefault(option => option.Level == level) ?? options[0];
    }

    /// <summary>Words "Automatic" again for a changed class name, without replacing the entry.</summary>
    /// <param name="options">The choices from <see cref="Create"/>.</param>
    /// <param name="className">The class name as it is typed.</param>
    public static void UpdateAutomatic(IReadOnlyList<GradeLevelOption> options, string className)
    {
        ArgumentNullException.ThrowIfNull(options);

        options[0].Label = AutomaticLabel(className);
    }

    private static string AutomaticLabel(string className) =>
        GradeLevels.FromClassName(className) is { } level
            ? TextResources.Format("Classes_GradeLevel_Automatic_Format", level.ToString(CultureInfo.InvariantCulture))
            : TextResources.Text("Classes_GradeLevel_Automatic_None");
}
