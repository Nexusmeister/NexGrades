using System.Numerics;

namespace NexGrades.Domain.Grading;

/// <summary>
/// An exact rational number, used for every intermediate result of an average. A <see cref="decimal"/> division
/// is cut after about 28 digits, so an average that lies exactly on a rounding midpoint could come out just below
/// it. <see cref="BigInteger"/> parts cannot overflow, however many grades, weights or levels of categories take
/// part. Only <see cref="ToDecimal"/> leaves exact arithmetic, and it is called once, on a finished result.
/// </summary>
internal sealed class Fraction
{
    private const int MaxDecimalScale = 28;

    private static readonly BigInteger MaxDecimalMantissa = (BigInteger.One << 96) - 1;

    private readonly BigInteger _numerator;

    // Always positive, and without a common factor with the numerator.
    private readonly BigInteger _denominator;

    private Fraction(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        _numerator = numerator / divisor;
        _denominator = denominator / divisor;
    }

    public static Fraction Zero { get; } = new(BigInteger.Zero, BigInteger.One);

    public bool IsZero => _numerator.IsZero;

    /// <summary>The exact value of <paramref name="value"/>.</summary>
    public static Fraction FromDecimal(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var mantissa = (new BigInteger((uint)bits[2]) << 64) | (new BigInteger((uint)bits[1]) << 32) | (uint)bits[0];
        var scale = (bits[3] >> 16) & 0xFF;
        return new Fraction(value < 0m ? -mantissa : mantissa, BigInteger.Pow(10, scale));
    }

    public Fraction Add(Fraction other) =>
        new((_numerator * other._denominator) + (other._numerator * _denominator), _denominator * other._denominator);

    public Fraction Multiply(Fraction other) =>
        new(_numerator * other._numerator, _denominator * other._denominator);

    public Fraction Divide(Fraction other) =>
        other.IsZero
            ? throw new DivideByZeroException()
            : new(_numerator * other._denominator, _denominator * other._numerator);

    /// <summary>
    /// The value as a <see cref="decimal"/> with as many decimals as fit, the rest cut off (towards zero). Cutting
    /// instead of rounding is what keeps the result of a later midpoint rounding right: a value below a midpoint is
    /// never lifted onto it, and a value on or above it never drops below it, because the midpoint itself is a
    /// <see cref="decimal"/>.
    /// </summary>
    public decimal ToDecimal()
    {
        var magnitude = BigInteger.Abs(_numerator);
        var scale = MaxDecimalScale;
        var mantissa = magnitude * BigInteger.Pow(10, scale) / _denominator;
        while (mantissa > MaxDecimalMantissa && scale > 0)
        {
            scale--;
            mantissa = magnitude * BigInteger.Pow(10, scale) / _denominator;
        }

        if (mantissa > MaxDecimalMantissa)
        {
            throw new OverflowException();
        }

        // Trailing zeros carry no information: an average of 2.4 stays 2.4.
        while (scale > 0 && (mantissa % 10).IsZero)
        {
            mantissa /= 10;
            scale--;
        }

        return new decimal(
            unchecked((int)(uint)(mantissa & uint.MaxValue)),
            unchecked((int)(uint)((mantissa >> 32) & uint.MaxValue)),
            unchecked((int)(uint)(mantissa >> 64)),
            _numerator.Sign < 0,
            (byte)scale);
    }
}
