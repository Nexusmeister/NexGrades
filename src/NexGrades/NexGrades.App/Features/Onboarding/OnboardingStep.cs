namespace NexGrades.App.Features.Onboarding;

/// <summary>The steps of the first-start onboarding, in the order the user sees them.</summary>
public enum OnboardingStep
{
    /// <summary>Explains what the onboarding sets up.</summary>
    Welcome,

    /// <summary>Shows the Active school year the first class goes into; nothing is entered.</summary>
    SchoolYear,

    /// <summary>Creates the first class.</summary>
    Class,

    /// <summary>Creates the first subject and assigns it to the class.</summary>
    Subject,

    /// <summary>Creates the first student in the class.</summary>
    Student,

    /// <summary>Summarises what was created and links to it.</summary>
    Done,
}
