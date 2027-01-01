using System.Globalization;
using NexGrades.App.Features.Classes;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Checks the grade level choices in German; the suite is pinned to en-US.</summary>
public class GradeLevelOptionsGermanTextTests
{
    [Fact]
    public void Create_WordsTheAutomaticChoiceInGerman_ForGermanUiCulture()
    {
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal("Automatisch (5)", GradeLevelOptions.Create("5A")[0].Label);
            Assert.Equal("Automatisch (keine)", GradeLevelOptions.Create("Test")[0].Label);
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
        }
    }
}
