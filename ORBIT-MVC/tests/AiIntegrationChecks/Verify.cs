// A tiny test helper in the same spirit as the other "Checks" projects in this folder: it prints one line per check and
// remembers failures, so a single run shows every problem instead of stopping at the first one.
internal static class Verify
{
    public static int Passed { get; private set; }
    public static List<string> Failures { get; } = [];

    public static void That(bool condition, string description)
    {
        if (condition)
        {
            Passed++;
            Console.WriteLine("  PASS  " + description);
        }
        else
        {
            Failures.Add(description);
            Console.WriteLine("  FAIL  " + description);
        }
    }

    /// <summary>Passes when the action throws an exception of type T (or a subclass).</summary>
    public static async Task ThrowsAsync<T>(Func<Task> action, string description) where T : Exception
    {
        try
        {
            await action();
            That(false, description + " (nothing was thrown)");
        }
        catch (T)
        {
            That(true, description);
        }
        catch (Exception ex)
        {
            That(false, description + $" (wrong exception: {ex.GetType().Name}: {ex.Message})");
        }
    }

    public static void Section(string title) => Console.WriteLine($"\n== {title} ==");
}
