using NexGrades.Domain.Time;

namespace ReleasedBetaFixture;

// The time of the simulated school years, which the program moves forward.
internal sealed class Clock : IClock
{
    public DateTime Now { get; set; }
}
