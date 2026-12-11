using System.IO;
using System.Xml.Linq;

namespace NexGrades.App.Tests.Composition;

/// <summary>Loads the App's XAML sources for the rule scans (design system and accessibility).</summary>
internal static class XamlSources
{
    /// <summary>The WPF presentation XML namespace.</summary>
    public static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>The XAML language XML namespace (<c>x:</c>).</summary>
    public static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The WPF-UI XML namespace.</summary>
    public static readonly XNamespace WpfUi = "http://schemas.lepo.co/wpfui/2022/xaml";

    /// <summary>Parses an inline XAML fragment under a root that declares the usual prefixes.</summary>
    public static XDocument Parse(string body) =>
        XDocument.Parse(
            $"""<Root xmlns="{Presentation}" xmlns:x="{Xaml}" xmlns:ui="{WpfUi}" xmlns:loc="clr-namespace:Loc">{body}</Root>""");

    /// <summary>Loads every <c>.xaml</c> file of <c>NexGrades.App</c>, skipping <c>obj</c> and <c>bin</c>.</summary>
    public static List<(string Path, XDocument Document)> Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "NexGrades.App")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return [.. Directory.EnumerateFiles(Path.Combine(dir.FullName, "NexGrades.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Select(p => (Path.GetRelativePath(dir.FullName, p), XDocument.Load(p)))];
    }
}
