using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexGrades.App.Tests.Composition;

/// <summary>
/// Scans the App's XAML sources for accessibility rules: every list-like control has a screen reader name that comes
/// from a localized resource or a binding, and every automation id is a stable, unique, literal id.
/// </summary>
public static partial class AccessibilityRulesTests
{
    private const string NameAttribute = "AutomationProperties.Name";
    private const string IdAttribute = "AutomationProperties.AutomationId";

    private static readonly HashSet<string> _namedControls = ["DataGrid", "ListView", "ListBox"];

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(\.[A-Z][A-Za-z0-9]*)+$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutomationIdPattern();

    [Fact]
    public static void ListControls_HaveALocalizedOrBoundAutomationName_InAllXamlFiles()
    {
        var files = XamlSources.Load();

        var found = files.Sum(f => f.Document.Descendants().Count(IsNamedControl));
        var offenders = FindUnnamedListControls(files);

        Assert.True(found >= 7, $"Only {found} DataGrid/ListView/ListBox elements were found, so the rule would pass nearly vacuously.");
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public static void AutomationIds_AreLiteralWellFormedUniqueAndOutsideTemplates_InAllXamlFiles()
    {
        var files = XamlSources.Load();

        var found = files.Sum(f => f.Document.Descendants().Count(e => e.Attribute(IdAttribute) is not null));
        var offenders = FindAutomationIdOffenders(files);

        Assert.True(found >= 40, $"Only {found} automation ids were found, so the rule would pass nearly vacuously.");
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public static void MainWindow_HasAStableAutomationId_ForEveryNavigationItem()
    {
        var mainWindow = XamlSources.Load().Single(f => f.Path.EndsWith("MainWindow.xaml", StringComparison.OrdinalIgnoreCase)).Document;
        var ids = mainWindow.Descendants().Select(e => (string?)e.Attribute(IdAttribute)).Where(v => v is not null).ToHashSet();

        foreach (var expected in new[] { "Nav.Home", "Nav.Students", "Nav.Classes", "Nav.Subjects", "Nav.SchoolYear", "Nav.Settings" })
        {
            Assert.Contains(expected, ids);
        }
    }

    [Fact]
    public static void FindUnnamedListControls_Flags_ControlWithoutAName()
    {
        var doc = XamlSources.Parse("""<ui:DataGrid x:Name="Grid"/>""");

        Assert.Single(FindUnnamedListControls([("bad.xaml", doc)]));
    }

    [Fact]
    public static void FindUnnamedListControls_Flags_ControlWithALiteralName()
    {
        var doc = XamlSources.Parse("""<ListBox AutomationProperties.Name="Students"/>""");

        Assert.Single(FindUnnamedListControls([("bad.xaml", doc)]));
    }

    [Fact]
    public static void FindUnnamedListControls_Flags_ControlWithAnEmptyName()
    {
        var doc = XamlSources.Parse("""<ListView AutomationProperties.Name=""/>""");

        Assert.Single(FindUnnamedListControls([("bad.xaml", doc)]));
    }

    [Fact]
    public static void FindUnnamedListControls_FlagsNothing_ForNamedControlsAndOtherElements()
    {
        var doc = XamlSources.Parse(
            """<StackPanel><ui:DataGrid AutomationProperties.Name="{loc:Text A}"/><ItemsControl/><ListBox AutomationProperties.Name="{Binding N}"/></StackPanel>""");

        Assert.Empty(FindUnnamedListControls([("clean.xaml", doc)]));
    }

    [Fact]
    public static void FindAutomationIdOffenders_FlagsNothing_ForLiteralWellFormedIds()
    {
        var doc = XamlSources.Parse("""<StackPanel><Button AutomationProperties.AutomationId="Page.Save"/><Button AutomationProperties.AutomationId="Page.Sub.Cancel2"/></StackPanel>""");

        Assert.Empty(FindAutomationIdOffenders([("clean.xaml", doc)]));
    }

    [Theory]
    [InlineData("{Binding Id}")]
    [InlineData("{loc:Text Some_Key}")]
    [InlineData("save")]
    [InlineData("Save")]
    [InlineData("Page.save")]
    [InlineData("Page.Save.")]
    [InlineData("Page Save.Button")]
    [InlineData("")]
    public static void FindAutomationIdOffenders_Flags_IdThatIsNotALiteralOfTheExpectedShape(string value)
    {
        var doc = XamlSources.Parse($"""<Button AutomationProperties.AutomationId="{value}"/>""");

        Assert.Single(FindAutomationIdOffenders([("bad.xaml", doc)]));
    }

    [Fact]
    public static void FindAutomationIdOffenders_Flags_DuplicateIdInOneFile()
    {
        var doc = XamlSources.Parse("""<StackPanel><Button AutomationProperties.AutomationId="Page.Save"/><Button AutomationProperties.AutomationId="Page.Save"/></StackPanel>""");

        Assert.Single(FindAutomationIdOffenders([("bad.xaml", doc)]));
    }

    [Fact]
    public static void FindAutomationIdOffenders_FlagsNothing_ForTheSameIdInDifferentFiles()
    {
        var doc = XamlSources.Parse("""<Button AutomationProperties.AutomationId="Page.Save"/>""");

        Assert.Empty(FindAutomationIdOffenders([("a.xaml", doc), ("b.xaml", doc)]));
    }

    [Fact]
    public static void FindAutomationIdOffenders_Flags_IdInsideADataTemplate()
    {
        var doc = XamlSources.Parse("""<DataTemplate><Button AutomationProperties.AutomationId="Page.Row"/></DataTemplate>""");

        Assert.Single(FindAutomationIdOffenders([("bad.xaml", doc)]));
    }

    private static bool IsNamedControl(XElement element) => _namedControls.Contains(element.Name.LocalName);

    private static bool IsLocalizedOrBound(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.StartsWith("{loc:Text ", StringComparison.Ordinal) || trimmed.StartsWith("{Binding", StringComparison.Ordinal);
    }

    private static List<string> FindUnnamedListControls(IReadOnlyList<(string Path, XDocument Document)> files)
    {
        var offenders = new List<string>();

        foreach (var (path, doc) in files)
        {
            foreach (var element in doc.Descendants().Where(IsNamedControl))
            {
                var name = (string?)element.Attribute(NameAttribute);
                if (!IsLocalizedOrBound(name))
                {
                    offenders.Add($"{path}: <{element.Name.LocalName}> needs {NameAttribute} as {{loc:Text ...}} or {{Binding ...}}, but has \"{name}\"");
                }
            }
        }

        return offenders;
    }

    private static List<string> FindAutomationIdOffenders(IReadOnlyList<(string Path, XDocument Document)> files)
    {
        var offenders = new List<string>();

        foreach (var (path, doc) in files)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in doc.Descendants())
            {
                var id = (string?)element.Attribute(IdAttribute);
                if (id is null)
                {
                    continue;
                }

                if (!AutomationIdPattern().IsMatch(id))
                {
                    offenders.Add($"{path}: {IdAttribute}=\"{id}\" is not a literal id like Area.Item");
                }
                else if (!seen.Add(id))
                {
                    offenders.Add($"{path}: {IdAttribute}=\"{id}\" is used more than once");
                }

                if (element.Ancestors().Any(a => a.Name.LocalName == "DataTemplate"))
                {
                    offenders.Add($"{path}: {IdAttribute}=\"{id}\" is inside a DataTemplate, so it would repeat per item");
                }
            }
        }

        return offenders;
    }
}
