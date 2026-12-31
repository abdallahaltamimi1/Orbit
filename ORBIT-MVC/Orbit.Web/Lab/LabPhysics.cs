namespace Orbit.Web.Lab;

/// <summary>
/// The physics of the laboratory: only formulas, in SI units, with angles in degrees at the edges. No random numbers and no AI.
/// The page has the same formulas (wwwroot/physics-lab/src/physics.js) to move the equipment, but every reading that is shown in a table, saved or analysed
/// is calculated here. The tests compare the two, so the picture and the numbers cannot drift apart.
/// </summary>
public static class LabPhysics
{
    public const double G = 9.81;                 // m/s²
    private const double AirDensity = 1.204;      // kg/m³ at 20 °C
    private const double SphereDrag = 0.47;
    private const double Rad = Math.PI / 180;

    /// <summary>What an instrument with this resolution shows. A real instrument rounds; it does not add an invented error.</summary>
    public static double Reading(double value, double resolution)
    {
        // The tiny term keeps a value that lies exactly on a half step from being rounded down by binary arithmetic.
        var steps = Math.Floor(Math.Abs(value) / resolution + 0.5 + 1e-9);
        return Math.Round(Math.Sign(value) * steps * resolution, 6);
    }

    // ---- Newton's second law: a cart pulled by a hanging mass ----------------------------------------------------------------------------

    public sealed record CartRun(double Weight, double Drag, bool Moves, double Acceleration, double? Time);

    public static CartRun Cart(double cart, double hanging, double frictionCoefficient, double distance)
    {
        var (weight, drag) = (hanging * G, frictionCoefficient * cart * G);
        // Friction can only hold the cart back, never push it.
        var acceleration = Math.Max(0, (weight - drag) / (cart + hanging));
        var moves = acceleration > 1e-6;
        return new(weight, drag, moves, acceleration, moves ? Math.Sqrt(2 * distance / acceleration) : null);
    }

    // ---- Free fall with the drag of the air ------------------------------------------------------------------------------------------------

    /// <summary>The speed at which the drag of the air is as strong as the weight.</summary>
    public static double TerminalSpeed(double mass, double radius) => Math.Sqrt(2 * mass * G / (AirDensity * SphereDrag * Math.PI * radius * radius));

    /// <summary>The exact time for a fall with drag that grows with v². Without air it would be √(2h/g).</summary>
    public static double FallTime(double height, double mass, double radius)
    {
        var terminal = TerminalSpeed(mass, radius);
        return terminal / G * Math.Acosh(Math.Exp(height * G / (terminal * terminal)));
    }

    // ---- Ohm's law -------------------------------------------------------------------------------------------------------------------------

    private const double Ammeter = 0.1, Voltmeter = 1e7;   // ohms: real meters are not perfect
    // A 12 V, 1.2 W tungsten lamp: the resistance of tungsten grows as T^1.2, and the hot filament gives its power away as light and heat (T⁴).
    private const double LampHot = 120, LampHotKelvin = 2700, Room = 293, LampPower = 1.2;

    public sealed record Circuit(double Volts, double Amps, double Resistance);

    private static double LampResistance(double kelvin) => LampHot * Math.Pow(kelvin / LampHotKelvin, 1.2);

    /// <summary>Resistance of the lamp once its filament gives away exactly the power that it takes.</summary>
    public static double SettledLampResistance(double voltage)
    {
        var loss = LampPower / (Math.Pow(LampHotKelvin, 4) - Math.Pow(Room, 4));
        var (low, high) = (Room, 4000d);
        for (var i = 0; i < 60; i++)
        {
            var middle = (low + high) / 2;
            var resistance = LampResistance(middle);
            var taken = voltage * voltage * resistance / ((resistance + Ammeter) * (resistance + Ammeter));
            if (taken > loss * (Math.Pow(middle, 4) - Math.Pow(Room, 4))) low = middle; else high = middle;
        }
        return LampResistance((low + high) / 2);
    }

    /// <param name="resistor">Ohms, or null for the lamp.</param>
    /// <param name="swapped">The two meters changed places: a common mistake, and the circuit answers as a real one does.</param>
    public static Circuit Current(double voltage, double? resistor, bool swapped, bool closed)
    {
        var cold = resistor ?? LampResistance(Room);
        if (!closed) return new(0, 0, cold);
        if (swapped)
        {
            // The voltmeter stands in the line and its huge resistance stops the current; the ammeter bridges the component.
            var pair = cold * Ammeter / (cold + Ammeter);
            var current = voltage / (Voltmeter + pair);
            return new(current * Voltmeter, current * pair / Ammeter, cold);
        }
        var resistance = resistor ?? SettledLampResistance(voltage);
        var load = resistance * Voltmeter / (resistance + Voltmeter);
        var amps = voltage / (load + Ammeter);
        return new(amps * load, amps, resistance);
    }

    // ---- Simple pendulum -------------------------------------------------------------------------------------------------------------------

    /// <summary>The exact period for any angle, by the arithmetic-geometric mean. 2π√(L/g) alone is only right for small angles.</summary>
    public static double PendulumPeriod(double length, double degrees)
    {
        var (a, b) = (1d, Math.Cos(degrees * Rad / 2));
        for (var i = 0; i < 8; i++) (a, b) = ((a + b) / 2, Math.Sqrt(a * b));
        return 2 * Math.PI * Math.Sqrt(length / G) / a;
    }

    // ---- Reflection and refraction ------------------------------------------------------------------------------------------------------------

    /// <param name="Refracted">Null when all light is reflected.</param>
    public sealed record Rays(double Reflected, double? Refracted, double? Critical);

    /// <summary>Snell's law: n₁ sin θ₁ = n₂ sin θ₂.</summary>
    public static Rays Refract(double angle, double from, double to)
    {
        double? critical = from > to ? Math.Asin(to / from) / Rad : null;
        var sine = from / to * Math.Sin(angle * Rad);
        return new(angle, sine > 1 ? null : Math.Asin(sine) / Rad, critical);
    }

    public static double Sin(double degrees) => Math.Sin(degrees * Rad);
}
