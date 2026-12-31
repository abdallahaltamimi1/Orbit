namespace Orbit.Web.Scheduling;

/// <summary>
/// The school week as ORBIT stores it: five days of at most seven periods. A period has one number, its slot:
/// <code>slot = day * 7 + period - 1     Sunday period 1 = 0, Monday period 1 = 7, Thursday period 7 = 34</code>
/// A set of periods is one number with a bit for each slot, so "Sunday period 1 and Monday period 1" is bit 0 and bit 7.
/// </summary>
public static class WeekGrid
{
    public const int Days = 5, Periods = 7, Slots = Days * Periods;
    public const long All = (1L << Slots) - 1;

    public static int Slot(int day, int period) => day * Periods + period - 1;
    public static int Day(int slot) => slot / Periods;
    public static int Period(int slot) => slot % Periods + 1;
    public static bool Has(long mask, int slot) => (mask >> slot & 1) == 1;

    /// <summary>The bits of these slots, or null when one of them is outside the week.</summary>
    public static long? Mask(IEnumerable<int> slots)
    {
        long mask = 0;
        foreach (var slot in slots)
        {
            if (slot is < 0 or >= Slots) return null;
            mask |= 1L << slot;
        }
        return mask;
    }

    public static List<int> List(long mask) => Enumerable.Range(0, Slots).Where(slot => Has(mask, slot)).ToList();

    public static string DayName(int day) => ServerText.Say(
        new[] { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس" }[day],
        new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday" }[day]);

    public static string SlotName(int slot) => ServerText.Say($"{DayName(Day(slot))}، الحصة {Period(slot)}", $"{DayName(Day(slot))}, period {Period(slot)}");
}

/// <summary>The week of one school: the length of each day, the periods without lessons, and the break.</summary>
public sealed record SchoolWeek(IReadOnlyList<int> PeriodsPerDay, long Blocked, int? BreakAfter)
{
    public static readonly SchoolWeek Default = new([7, 7, 7, 7, 7], 0, null);

    /// <summary>The periods in which lessons may be held.</summary>
    public long Open { get; } = Enumerable.Range(0, WeekGrid.Slots)
        .Where(slot => WeekGrid.Period(slot) <= PeriodsPerDay[WeekGrid.Day(slot)] && !WeekGrid.Has(Blocked, slot))
        .Aggregate(0L, (mask, slot) => mask | 1L << slot);

    public int OpenCount => System.Numerics.BitOperations.PopCount((ulong)Open);
    public int SchoolDays => Enumerable.Range(0, WeekGrid.Days).Count(day => OpenOn(day).Any());
    public IEnumerable<int> OpenOn(int day) => Enumerable.Range(day * WeekGrid.Periods, WeekGrid.Periods).Where(slot => WeekGrid.Has(Open, slot));

    /// <summary>True when the second period follows the first one directly, without a break between them.</summary>
    public bool Follows(int slot, int next) => next == slot + 1 && WeekGrid.Day(slot) == WeekGrid.Day(next) && WeekGrid.Period(slot) != BreakAfter;
}
