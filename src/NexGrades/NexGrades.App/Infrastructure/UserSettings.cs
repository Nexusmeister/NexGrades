using System.Text.Json.Serialization;
using NexGrades.App.Localization;
using NexGrades.App.Theming;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// The user's app preferences that are kept outside the database, in <c>settings.json</c> next to it, so they can be
/// read before the database is migrated. A missing or unreadable file means these defaults.
/// </summary>
public sealed record UserSettings
{
    /// <summary>Whether the app checks for updates shortly after it starts. On by default.</summary>
    public bool AutoCheckForUpdates { get; init; } = true;

    /// <summary>Whether beta releases are offered as updates as well. Off by default, and turning it off never downgrades.</summary>
    public bool ReceiveBetaUpdates { get; init; }

    /// <summary>The colour theme: follow Windows (the default), or always light or dark.</summary>
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>
    /// The app language: follow Windows (the default), or always English or German. A change applies after a restart.
    /// </summary>
    public LanguagePreference Language { get; init; } = LanguagePreference.System;

    /// <summary>
    /// The app version that last started successfully against the default database, or <see langword="null"/> when
    /// unknown. It names the backup taken before the next migration.
    /// </summary>
    public string? LastRunVersion { get; init; }

    /// <summary>
    /// How far the first-start onboarding got. It is progress, not a preference: "Reset settings" keeps it, and an
    /// applied database reset returns it to <see cref="OnboardingState.NotStarted"/>. A missing property in an older
    /// file means <see cref="OnboardingState.NotStarted"/>.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<OnboardingState>))]
    public OnboardingState OnboardingState { get; init; } = OnboardingState.NotStarted;
}
