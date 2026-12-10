namespace NexGrades.Domain.Onboarding;

/// <summary>
/// How far the first-start onboarding got. It is progress, not a preference: the App keeps it in
/// <c>settings.json</c>, and an applied database reset returns it to <see cref="NotStarted"/>.
/// </summary>
public enum OnboardingState
{
    /// <summary>The onboarding was never finished or dismissed; it may be offered when the grade book is empty.</summary>
    NotStarted,

    /// <summary>The user went through the onboarding to its last step.</summary>
    Completed,

    /// <summary>The user left the onboarding before its last step; it is not offered again by itself.</summary>
    Dismissed,
}
