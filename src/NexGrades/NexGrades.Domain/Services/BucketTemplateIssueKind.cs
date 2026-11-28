namespace NexGrades.Domain.Services;

/// <summary>What a <see cref="BucketTemplateIssue"/> reports about a subject's bucket template layout.</summary>
public enum BucketTemplateIssueKind
{
    /// <summary>No template is active; a subject keeps at least one.</summary>
    NoActiveTemplate,

    /// <summary>A template's name is empty after trimming.</summary>
    NameEmpty,

    /// <summary>A template's name is longer than <see cref="BucketTemplateLayout.MaxNameLength"/> after trimming.</summary>
    NameTooLong,

    /// <summary>An active template's weight is outside <see cref="BucketTemplateLayout.MinWeight"/> to <see cref="BucketTemplateLayout.MaxWeight"/>.</summary>
    WeightOutOfRange,

    /// <summary>An active template's weight is not a whole percent.</summary>
    WeightNotWhole,

    /// <summary>The weights of the active templates do not add up to <see cref="BucketTemplateLayout.RequiredWeightTotal"/>.</summary>
    WeightTotalNotHundred,
}
