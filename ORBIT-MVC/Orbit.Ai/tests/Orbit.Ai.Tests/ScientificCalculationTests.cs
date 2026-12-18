using Orbit.Ai.Calculation;

namespace Orbit.Ai.Tests;

public class ScientificCalculationTests
{
    [Theory]
    [InlineData(500, "GHz", "Hz", 500000000000)]
    [InlineData(5.6, "g", "kg", 0.0056)]
    [InlineData(54, "km/h", "m/s", 15)]
    [InlineData(2, "h", "s", 7200)]
    [InlineData(1, "fm", "m", 0.000000000000001)]
    [InlineData(0.000001, "fm", "km", 0.000000000000000000000001)]
    public void Converts_compatible_quantities(double value, string from, string to, double expected)
    {
        Assert.True(ScientificCalculator.TryConvert((decimal)value, from, to, out var result));
        Assert.Equal((decimal)expected, result.Value);
        Assert.Contains(from, result.Trace);
        Assert.Contains(to, result.Trace);
    }

    [Fact] public void Rejects_incompatible_dimensions()
        => Assert.False(ScientificCalculator.TryConvert(5, "kg", "s", out _));

    [Fact] public void Rejects_unit_factors_below_decimal_precision()
        => Assert.False(ScientificCalculator.TryConvert(1, "fm^2", "m^2", out _));

    [Theory]
    [InlineData("3.020", 4)]
    [InlineData("2.050", 4)]
    [InlineData("0.00450", 3)]
    [InlineData("500", 1)]
    [InlineData("3.020e5", 4)]
    [InlineData("٣٫٠٢٠×١٠⁵", 4)]
    public void Counts_significant_figures(string number, int expected)
        => Assert.Equal(expected, ScientificCalculator.CountSignificantFigures(number));

    [Theory]
    [InlineData(233.77, 2, 230)]
    [InlineData(2.778, 2, 2.8)]
    [InlineData(0.003456, 2, 0.0035)]
    [InlineData(125, 2, 130)]
    [InlineData(-125, 2, -130)]
    public void Rounds_to_requested_significant_figures(double value, int figures, double expected)
    {
        Assert.True(ScientificCalculator.TryRoundSignificant((decimal)value, figures, out var rounded));
        Assert.Equal((decimal)expected, rounded);
    }

    [Theory]
    [InlineData("13.89 / 5", 2.778)]
    [InlineData("2 × 60 × 60", 7200)]
    [InlineData("500 * 10^9", 500000000000)]
    [InlineData("١٣٫٨٩ / ٥", 2.778)]
    [InlineData("1.2e3 + 5", 1205)]
    [InlineData("٣٫٠٢٠×١٠⁵", 302000)]
    public void Evaluates_allowlisted_arithmetic(string expression, double expected)
    {
        Assert.True(ScientificCalculator.TryEvaluate(expression, out var result));
        Assert.Equal((decimal)expected, result);
    }

    [Theory]
    [InlineData("5 / 0")]
    [InlineData("5 + unknown")]
    [InlineData("System.IO.File.Delete('x')")]
    public void Rejects_unsupported_or_unsafe_expressions(string expression)
        => Assert.False(ScientificCalculator.TryEvaluate(expression, out _));
}
