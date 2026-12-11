using System.IO;
using System.Text.RegularExpressions;

namespace NexGrades.App.Tests.Composition;

/// <summary>
/// Scans the App's C# sources for icons that are not the 24 size. The 32 and 20 sizes of a
/// <c>SymbolRegular</c> render as a letter in a snackbar, so code uses the *24 glyphs only.
/// </summary>
public static partial class SnackbarIconRulesTests
{
    [GeneratedRegex(@"SymbolRegular\.(?<name>\w+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IconPattern();

    [Fact]
    public static void SnackbarIcons_Use24Size_InAppCode()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "NexGrades.App")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var offenders = new List<string>();
        var icons = 0;
        var sep = Path.DirectorySeparatorChar;

        foreach (var path in Directory.EnumerateFiles(Path.Combine(dir.FullName, "NexGrades.App"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)))
        {
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match match in IconPattern().Matches(lines[i]))
                {
                    icons++;
                    if (!match.Groups["name"].Value.EndsWith("24", StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetRelativePath(dir.FullName, path)}:{i + 1}");
                    }
                }
            }
        }

        Assert.True(icons > 0, "No SymbolRegular icon found; the scan is not reaching the App sources.");
        Assert.True(offenders.Count == 0, "Icons that are not the 24 size: " + string.Join(", ", offenders));
    }
}
