namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// Tests that change the process-wide applied UI cultures (<c>TextResources.SetApplied</c> and
/// <c>CultureInfo.DefaultThreadCurrent*</c>) run one at a time and apart from all other tests (xUnit runs a collection
/// that disables parallelization after the parallel ones), so no other test reads text or formats while a culture is
/// applied.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AppliedCultureState
{
    public const string Name = "AppliedCulture";
}
