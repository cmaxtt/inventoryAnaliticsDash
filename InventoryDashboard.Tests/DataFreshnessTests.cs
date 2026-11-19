using InventoryDashboard.Domain;

namespace InventoryDashboard.Tests;

/// <summary>
/// The staleness rule is the only thing standing between an operator and a dashboard that
/// silently reports old sales as current: every sales window is anchored to MAX(InvoiceDate).
/// </summary>
public class DataFreshnessTests
{
    private static readonly DateTime Now = new(2026, 11, 19, 14, 30, 0, DateTimeKind.Local);

    [Fact]
    public void FreshData_ProducesNoWarning()
    {
        Assert.Null(DataFreshness.Describe(Now.Date.AddDays(-1), Now, 3));
        Assert.Null(DataFreshness.Describe(Now.Date, Now, 3));
    }

    [Fact]
    public void DataAtTheThreshold_Warns()
    {
        var warning = DataFreshness.Describe(Now.Date.AddDays(-3), Now, 3);

        Assert.NotNull(warning);
        Assert.Contains("3 days ago", warning);
    }

    [Fact]
    public void StaleData_NamesTheDateAndTheGap()
    {
        var warning = DataFreshness.Describe(new DateTime(2026, 11, 7), Now, 3);

        Assert.NotNull(warning);
        Assert.Contains("2026-11-07", warning);
        Assert.Contains("12 days ago", warning);
    }

    [Fact]
    public void TimeOfDayDoesNotMatter()
    {
        // The rule compares calendar days, so a refresh at 00:05 must not look a day staler.
        var lateMorning = DataFreshness.Describe(new DateTime(2026, 11, 17), new DateTime(2026, 11, 19, 23, 59, 0), 3);
        var earlyMorning = DataFreshness.Describe(new DateTime(2026, 11, 17), new DateTime(2026, 11, 19, 0, 1, 0), 3);

        Assert.Null(lateMorning);
        Assert.Null(earlyMorning);
    }

    [Fact]
    public void FutureDatedSales_Warn()
    {
        var warning = DataFreshness.Describe(Now.Date.AddDays(5), Now, 3);

        Assert.NotNull(warning);
        Assert.Contains("future", warning);
    }

    [Fact]
    public void MissingAnchorDate_IsNotReportedAsStale()
    {
        // A target with no invoices at all yields default(DateTime); that is an empty target,
        // not a stale one, and the KPI panel already shows it as having no data.
        Assert.Null(DataFreshness.Describe(default, Now, 3));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1000, 365)]
    public void Threshold_IsClampedToASaneRange(int configured, int effective)
    {
        // configured=0 must behave like 1 day, not "everything is stale".
        Assert.Null(DataFreshness.Describe(Now.Date.AddDays(-(effective - 1)), Now, configured));
        Assert.NotNull(DataFreshness.Describe(Now.Date.AddDays(-effective), Now, configured));
    }
}
