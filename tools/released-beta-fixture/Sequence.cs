namespace ReleasedBetaFixture;

// The varying numbers of the school: a linear congruential sequence written out here, so that every run, on every
// runtime, writes the same school. Nothing here needs to be unpredictable.
internal sealed class Sequence(ulong seed)
{
    private ulong _state = seed;

    public int Next(int maximum)
    {
        _state = unchecked((_state * 6364136223846793005UL) + 1442695040888963407UL);
        return (int)((_state >> 33) % (ulong)maximum);
    }

    public int Next(int minimum, int maximum) => minimum + Next(maximum - minimum);
}
