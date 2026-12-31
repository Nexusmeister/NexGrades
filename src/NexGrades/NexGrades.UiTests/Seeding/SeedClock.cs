using NexGrades.Domain.Time;

namespace NexGrades.UiTests.Seeding;

/// <summary>A clock the seeding sets, so that a student can have joined on the first day of the school year.</summary>
internal sealed class SeedClock : IClock
{
    public DateTime Now { get; set; } = DateTime.Now;
}
