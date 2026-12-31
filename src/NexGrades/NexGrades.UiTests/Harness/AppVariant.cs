using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace NexGrades.UiTests.Harness;

/// <summary>The appearance a test starts the app with, by the names <c>settings.json</c> uses.</summary>
/// <param name="Theme"><c>Light</c> or <c>Dark</c>.</param>
/// <param name="Language"><c>English</c> or <c>German</c>.</param>
public sealed record AppVariant(string Theme, string Language)
{
    /// <summary>Light theme, English.</summary>
    public static AppVariant Default { get; } = new("Light", "English");

    /// <summary>
    /// The UI text of a resource key in this language, read from the App's resource files, so that a reworded text
    /// does not break a test.
    /// </summary>
    public string Text(string key)
    {
        var sources = typeof(AppVariant).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(a => string.Equals(a.Key, "NexGradesAppSources", StringComparison.Ordinal)).Value!;
        var german = string.Equals(Language, "German", StringComparison.Ordinal);
        return Directory.EnumerateFiles(sources, german ? "*Strings.de.resx" : "*Strings.resx", SearchOption.AllDirectories)
            .SelectMany(file => XDocument.Load(file).Root!.Elements("data"))
            .Single(data => string.Equals((string?)data.Attribute("name"), key, StringComparison.Ordinal))
            .Element("value")!.Value;
    }

    /// <summary>A part of screenshot file names, e.g. <c>dark-german</c>.</summary>
    public override string ToString() => $"{Theme}-{Language}".ToLowerInvariant();
}
