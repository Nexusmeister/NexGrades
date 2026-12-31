namespace NexGrades.UiTests.Harness;

/// <summary>The appearance a test starts the app with, by the names <c>settings.json</c> uses.</summary>
/// <param name="Theme"><c>Light</c> or <c>Dark</c>.</param>
/// <param name="Language"><c>English</c> or <c>German</c>.</param>
public sealed record AppVariant(string Theme, string Language)
{
    /// <summary>Light theme, English.</summary>
    public static AppVariant Default { get; } = new("Light", "English");

    private bool IsGerman => string.Equals(Language, "German", StringComparison.Ordinal);

    /// <summary>The text of a dialog's cancel button. Library dialogs give their buttons no automation id.</summary>
    public string CancelText => IsGerman ? "Abbrechen" : "Cancel";

    /// <summary>The name of the settings item in the sidebar, which shows that the language took effect.</summary>
    public string SettingsNavigationText => IsGerman ? "Einstellungen" : "Settings";

    /// <summary>A part of screenshot file names, e.g. <c>dark-german</c>.</summary>
    public override string ToString() => $"{Theme}-{Language}".ToLowerInvariant();
}
