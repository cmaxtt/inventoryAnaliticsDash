namespace InventoryDashboard.Domain;

/// <summary>
/// Freshness rule for the POS sales anchor. Every sales window in the dashboard is expressed
/// relative to <c>MAX(InvoiceDate)</c>, so a target that stopped receiving sales still looks
/// current: the 30-day figures simply re-anchor to older dates. This helper turns that silent
/// condition into an explicit operator warning.
/// </summary>
public static class DataFreshness
{
    /// <summary>
    /// Returns a warning when the newest sales date is older than <paramref name="warningDays"/>,
    /// or when it is unusably far in the future (a clock or target mistake). Returns null when the
    /// data is fresh enough to present without qualification.
    /// </summary>
    public static string? Describe(DateTime dataAsOf, DateTime now, int warningDays)
    {
        if (dataAsOf == default) return null;

        var threshold = Math.Clamp(warningDays, 1, 365);
        var days = (now.Date - dataAsOf.Date).Days;

        if (days >= threshold)
            return $"Sales data ends {dataAsOf:yyyy-MM-dd}, {days} days ago. " +
                   "Velocity, cover, and replenishment figures are anchored to that date and may be stale.";

        // A sales date beyond "tomorrow" cannot come from a healthy POS database; it means a wrong
        // target, a restored backup, or a server clock problem.
        if (days <= -2)
            return $"Sales data is dated {dataAsOf:yyyy-MM-dd}, which is in the future. " +
                   "Check the SQL Server clock and the configured database.";

        return null;
    }
}
