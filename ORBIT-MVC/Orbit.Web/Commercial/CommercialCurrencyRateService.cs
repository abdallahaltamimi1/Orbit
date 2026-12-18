using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

/// <summary>
/// The one admin-configurable exchange rate a non-USD provider (today, only JoPACC/JOD) converts through.
/// Follows the exact same read/write/audit shape as <see cref="CommercialAdminConfigService"/>'s plan-price
/// methods, kept in its own small service because it is not a "price" - it is a unit conversion, used by the
/// checkout page (to preview the converted amount before Pay) and by the JoPACC provider itself (to compute
/// what to actually charge).
/// </summary>
public sealed class CommercialCurrencyRateService(OrbitIdentityContext db)
{
    public async Task<CommercialCurrencyRate?> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct) =>
        await db.Set<CommercialCurrencyRate>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.FromCurrency == fromCurrency && x.ToCurrency == toCurrency, ct);

    public async Task SetRateAsync(Guid adminId, string fromCurrency, string toCurrency, decimal rate, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        if (fromCurrency != "USD" || toCurrency != "JOD" || rate <= 0 ||
            rate > 999999999999.999999m || decimal.Round(rate, 6) != rate)
            throw new ArgumentOutOfRangeException(nameof(rate), "Enter a positive USD-to-JOD rate with at most six decimal places.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("A reason of 1 to 500 characters is required.", nameof(reason));
        var row = await db.Set<CommercialCurrencyRate>().SingleOrDefaultAsync(
            x => x.FromCurrency == fromCurrency && x.ToCurrency == toCurrency, ct);
        var before = row is null ? "none" : row.Rate.ToString("0.000000");
        if (row is null)
        {
            row = new CommercialCurrencyRate { FromCurrency = fromCurrency, ToCurrency = toCurrency };
            db.Add(row);
        }
        row.Rate = rate;
        row.UpdatedByAdminId = adminId;
        row.UpdatedAt = now;
        db.Add(new CommercialAdminAudit
        {
            Id = Guid.NewGuid(), AdminId = adminId, Action = "SetCurrencyRate",
            EntityKind = "CommercialCurrencyRate", EntityId = $"{fromCurrency}->{toCurrency}", Reason = reason.Trim(),
            Details = $"{before} -> {rate:0.000000}", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Converts a whole-cents USD amount into another currency and rounds it the way that currency
    /// actually needs - JOD's subunit is the fils (1/1000 JOD), not the cent (1/100), so it needs 3 decimal
    /// places, not 2. Rounds away from zero so the customer is never charged a fraction less than they were
    /// shown on the checkout preview. Both the checkout preview and the real charge call this same method, so
    /// what the customer sees before paying is exactly what gets charged.</summary>
    public static decimal ConvertAndRound(int fromAmountCents, decimal rate, int decimalPlaces = 3) =>
        Math.Round(fromAmountCents / 100m * rate, decimalPlaces, MidpointRounding.AwayFromZero);
}
