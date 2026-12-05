using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

public class PeriodsTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Theory]
    [InlineData(Period.Days7, 2026, 11, 27, 7)]
    [InlineData(Period.Days30, 2026, 11, 4, 30)]
    [InlineData(Period.Months3, 2026, 9, 4, 91)]
    [InlineData(Period.Year1, 2025, 12, 4, 365)]
    public void Full_range_ends_today_inclusive(Period period, int y, int m, int d, int days)
    {
        var range = Periods.Full(period, Today);

        Assert.Equal(new DateOnly(y, m, d), range.Start);
        Assert.Equal(Today, range.End);
        Assert.Equal(days, range.Days);
    }

    [Fact]
    public void Range_is_clipped_to_tracking_start()
    {
        var range = Periods.For(Period.Year1, Today, trackingStart: new DateOnly(2026, 3, 12));

        Assert.Equal(new DateOnly(2026, 3, 12), range.Start);
        Assert.Equal(267, range.Days);
    }

    [Fact]
    public void Tracking_start_before_range_does_not_change_it()
    {
        var range = Periods.For(Period.Days7, Today, trackingStart: new DateOnly(2020, 1, 1));

        Assert.Equal(Periods.Full(Period.Days7, Today), range);
    }

    [Fact]
    public void Tracking_start_in_future_gives_today_only()
    {
        var range = Periods.For(Period.Days30, Today, trackingStart: Today.AddDays(5));

        Assert.Equal(new DateRange(Today, Today), range);
    }

    [Fact]
    public void Previous_is_same_length_directly_before()
    {
        var previous = Periods.Previous(Period.Days30, Today);

        Assert.Equal(new DateOnly(2026, 10, 5), previous.Start);
        Assert.Equal(new DateOnly(2026, 11, 3), previous.End);
        Assert.Equal(30, previous.Days);
    }

    [Fact]
    public void One_year_from_leap_day()
    {
        var range = Periods.Full(Period.Year1, new DateOnly(2028, 2, 29));

        Assert.Equal(new DateOnly(2027, 3, 1), range.Start);
        Assert.Equal(366, range.Days);
    }

    [Theory]
    [InlineData(Period.Days7, "7D")]
    [InlineData(Period.Days30, "30D")]
    [InlineData(Period.Months3, "3M")]
    [InlineData(Period.Year1, "1Y")]
    public void Labels(Period period, string label) => Assert.Equal(label, Periods.Label(period));
}
