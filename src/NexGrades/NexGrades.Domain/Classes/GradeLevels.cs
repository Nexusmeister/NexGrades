using System.Globalization;
using System.Text;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Classes;

/// <summary>
/// The grade level (German <em>Klassenstufe</em>) of a class: the one the teacher chose, otherwise the one its name says
/// without doubt, otherwise unknown. It selects the bucket layout of a subject when a class gets the subject. The level
/// read from a name is derived every time and never stored.
/// </summary>
public static class GradeLevels
{
    /// <summary>The lowest grade level.</summary>
    public const int Min = 1;

    /// <summary>The highest grade level.</summary>
    public const int Max = 13;

    /// <summary>
    /// Reads the grade level from a class name such as "5A", "10 b" or "3. Klasse": the name starts with a number from
    /// <see cref="Min"/> to <see cref="Max"/>, and no other digit follows. A name that can mean something else has no
    /// level: "1/2" may be a mixed-age class, "5.2" the second class of its year, and "Igel" says nothing.
    /// </summary>
    /// <param name="name">The class name.</param>
    /// <returns>The level, or <see langword="null"/> when the name does not say one without doubt.</returns>
    public static int? FromClassName(string? name)
    {
        var trimmed = name.AsSpan().Trim();
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits]))
        {
            digits++;
        }

        if (digits is < 1 or > 2)
        {
            return null;
        }

        // Any number sign counts, such as a superscript or a fraction: in doubt the level is unknown. Runes, because
        // some of those signs take two chars.
        foreach (var rune in trimmed[digits..].EnumerateRunes())
        {
            if (Rune.IsNumber(rune))
            {
                return null;
            }
        }

        var level = int.Parse(trimmed[..digits], NumberStyles.None, CultureInfo.InvariantCulture);
        return level is >= Min and <= Max ? level : null;
    }

    /// <summary>The level of a class: <paramref name="gradeLevelOverride"/> when it is set, otherwise the one of its name.</summary>
    /// <param name="gradeLevelOverride">The level the teacher chose, or <see langword="null"/>.</param>
    /// <param name="className">The class name.</param>
    /// <returns>The level, or <see langword="null"/> when it is unknown.</returns>
    public static int? Resolve(int? gradeLevelOverride, string className) =>
        gradeLevelOverride ?? FromClassName(className);

    /// <summary>Requires a level from <see cref="Min"/> to <see cref="Max"/>.</summary>
    /// <param name="gradeLevel">The level to check.</param>
    /// <exception cref="InvariantViolationException">The level is out of range.</exception>
    public static void Validate(int gradeLevel)
    {
        if (gradeLevel is < Min or > Max)
        {
            throw new InvariantViolationException(string.Create(
                CultureInfo.InvariantCulture, $"Grade level {gradeLevel} must be from {Min} to {Max}."));
        }
    }

    /// <summary>Requires a level from <see cref="Min"/> to <see cref="Max"/>, or none.</summary>
    /// <param name="gradeLevelOverride">The level to check, or <see langword="null"/>.</param>
    /// <exception cref="InvariantViolationException">The level is out of range.</exception>
    internal static void ValidateOverride(int? gradeLevelOverride)
    {
        if (gradeLevelOverride is { } level)
        {
            Validate(level);
        }
    }
}
