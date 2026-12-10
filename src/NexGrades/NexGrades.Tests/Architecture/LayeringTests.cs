using System.Reflection;
using NexGrades.Data;
using NexGrades.Domain.Auditing;

namespace NexGrades.Tests.Architecture;

/// <summary>
/// Checks the dependency direction App to Domain to Data from the compiled references. The test project targets
/// plain <c>net11.0</c>, so WPF is only named here, never loaded.
/// </summary>
public class LayeringTests
{
    private static string[] ReferencedNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name!)];

    [Fact]
    public void DataAssembly_ReferencesNeitherDomainNorApp()
    {
        var references = ReferencedNames(typeof(AppDbContext).Assembly);

        Assert.DoesNotContain("NexGrades.Domain", references);
        Assert.DoesNotContain("NexGrades.App", references);
    }

    [Fact]
    public void DomainAssembly_ReferencesNeitherAppNorWpf()
    {
        var references = ReferencedNames(typeof(ClosedYearAuditInterceptor).Assembly);

        Assert.DoesNotContain("NexGrades.App", references);
        Assert.DoesNotContain("PresentationFramework", references);
        Assert.DoesNotContain("PresentationCore", references);
        Assert.DoesNotContain("WindowsBase", references);
        Assert.DoesNotContain(references, name => name.StartsWith("Wpf.Ui", StringComparison.Ordinal));
    }
}
