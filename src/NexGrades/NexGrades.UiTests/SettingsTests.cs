using System.IO;
using System.Windows.Automation;
using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

/// <summary>What the Settings page says about this installation.</summary>
public sealed class SettingsTests
{
    [UiTheory]
    [InlineData("Light", "English")]
    [InlineData("Dark", "German")]
    public void SaveLocation_ShowsTheFolderOfTheDatabaseInUse(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        AppSession.Run("settings-save-location", variant, onboarding: false, app =>
        {
            app.Navigate("Nav.Settings");

            // The harness overrides the database with a `sqlite` connection string, so this is not the default folder.
            var path = app.Element("Settings.SaveLocation.Path");
            var value = (ValuePattern)path.GetCurrentPattern(ValuePattern.Pattern);
            Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(app.DatabasePath)), value.Current.Value);
            Assert.True(value.Current.IsReadOnly);
            Assert.True(path.Current.IsKeyboardFocusable);
            Assert.Equal(variant.Text("Settings_SaveLocation_Header"), path.Current.Name);
            Assert.Equal(variant.Text("Settings_SaveLocation_Open"), app.NameOf("Settings.SaveLocation.Open"));
            app.Screenshot("settings-save-location");
        });
    }
}
