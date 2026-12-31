using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// Says what an exception from the database really means. SQL Server's driver does not always report a cancelled command as a cancellation:
/// depending on the moment, the same cancelled token gives (measured, see docs/AI-CANCELLATION-RELIABILITY-2026-12-23.md)
///   * an <see cref="OperationCanceledException"/>: the normal case;
///   * a <see cref="SqlException"/> whose errors all have the number 0 and the class 11 ("Operation cancelled by user");
///   * a <see cref="DbUpdateException"/> around an <see cref="InvalidOperationException"/> of the driver: a save that was waiting for its rows.
/// A database timeout has the number -2, and every other failure has its own number. They are never a cancellation, not even when somebody
/// asked for one at the same moment.
/// </summary>
public static class DatabaseErrors
{
    private const int TimeoutNumber = -2, CancelledNumber = 0;
    private const string CancelledText = "Operation cancelled by user.";
    private const byte CancelledClass = 11;   // a lost connection also has the number 0, but the class 20

    /// <summary>True only when <paramref name="ct"/> was cancelled AND the exception is the driver's way to report exactly that.</summary>
    public static bool IsCancellation(Exception exception, CancellationToken ct)
    {
        if (!ct.IsCancellationRequested) return false;
        return exception switch
        {
            OperationCanceledException => true,
            SqlException sql => sql.Errors.Count > 0 && sql.Errors.Cast<SqlError>().All(x => x.Number == CancelledNumber && x.Class == CancelledClass),
            // This one has no number, so the exact type and the driver's exact text are needed too. With another text it counts as a failure:
            // a cancellation reported as a failure can be tried again, but a failure reported as a cancellation would be hidden.
            DbUpdateException { InnerException: InvalidOperationException { Message: CancelledText } inner } => inner.GetType() == typeof(InvalidOperationException),
            DbUpdateException { InnerException: { } inner } => IsCancellation(inner, ct),
            _ => false
        };
    }

    /// <summary>A short safe code for a failure that is not a cancellation: DatabaseTimeout, DatabaseError, or null when it is not the database.</summary>
    public static string? FailureCode(Exception exception)
    {
        for (var at = exception; at is not null; at = at.InnerException)
            if (at is SqlException sql) return sql.Errors.Cast<SqlError>().Any(x => x.Number == TimeoutNumber) ? "DatabaseTimeout" : "DatabaseError";
        return exception is DbUpdateException ? "DatabaseError" : null;
    }

    /// <summary>Runs database work and reports a cancellation always as an <see cref="OperationCanceledException"/>. Every other exception passes unchanged.</summary>
    public static async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        try { return await work(); }
        catch (Exception ex) when (ex is not OperationCanceledException && IsCancellation(ex, ct))
        {
            throw new OperationCanceledException("The database work was cancelled.", ex, ct);
        }
    }
}
