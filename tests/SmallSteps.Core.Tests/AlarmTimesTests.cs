using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

public class AlarmTimesTests
{
    // Thu 3 Dec 2026
    private static readonly DateOnly Created = new(2026, 11, 1);

    private static Habit Read(TimeOnly? at, int before = 0, IReadOnlySet<DayOfWeek>? days = null, IReadOnlySet<DateOnly>? rests = null) =>
        new("h1", "Read", "book-open", null, days ?? Habit.EveryDay, Created, Reminder: at, Rests: rests, RemindBefore: before);

    [Fact]
    public void Rings_before_the_habit_time_today()
    {
        var next = AlarmTimes.Next(Read(new(7, 0), before: 5), new DateTime(2026, 12, 3, 6, 0, 0));

        Assert.Equal(new DateTime(2026, 12, 3, 6, 55, 0), next);
    }

    [Fact]
    public void Past_todays_time_it_rings_tomorrow()
    {
        var next = AlarmTimes.Next(Read(new(7, 0)), new DateTime(2026, 12, 3, 7, 0, 0));

        Assert.Equal(new DateTime(2026, 12, 4, 7, 0, 0), next);
    }

    [Fact]
    public void A_day_already_done_is_skipped()
    {
        var today = new DateOnly(2026, 12, 3);
        var next = AlarmTimes.Next(Read(new(19, 0)), new DateTime(2026, 12, 3, 9, 0, 0), d => d == today);

        Assert.Equal(new DateTime(2026, 12, 4, 19, 0, 0), next);
    }

    [Fact]
    public void Only_on_the_habits_days_and_not_on_rest_days()
    {
        // Thu now; weekdays only; Fri is a rest day → Mon
        var habit = Read(new(8, 0), days: Habit.Weekdays, rests: new HashSet<DateOnly> { new(2026, 12, 4) });

        var next = AlarmTimes.Next(habit, new DateTime(2026, 12, 3, 9, 0, 0));

        Assert.Equal(new DateTime(2026, 12, 7, 8, 0, 0), next);
    }

    [Fact]
    public void Asking_before_a_habit_just_after_midnight_rings_the_evening_before()
    {
        var next = AlarmTimes.Next(Read(new(0, 10), before: 30), new DateTime(2026, 12, 3, 22, 0, 0));

        Assert.Equal(new DateTime(2026, 12, 3, 23, 40, 0), next);
    }

    [Fact]
    public void No_reminder_or_archived_means_no_alarm()
    {
        Assert.Null(AlarmTimes.Next(Read(null), new DateTime(2026, 12, 3, 6, 0, 0)));
        Assert.Null(AlarmTimes.Next(Read(new(7, 0)) with { Archived = true }, new DateTime(2026, 12, 3, 6, 0, 0)));
    }
}
