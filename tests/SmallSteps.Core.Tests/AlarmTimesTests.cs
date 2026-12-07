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

    private static Habit Water(ReminderRepeat? repeat) =>
        new("w", "Water", "droplet", null, Habit.EveryDay, Created, Target: 8, Reminder: new(9, 0), Repeat: repeat);

    [Fact]
    public void A_repeating_reminder_comes_every_few_hours_until_its_end()
    {
        var water = Water(new(2, new(21, 0)));

        Assert.Equal([9, 11, 13, 15, 17, 19, 21], water.ReminderTimes.Select(t => t.Hour));
        Assert.Equal(new DateTime(2026, 12, 3, 13, 0, 0), AlarmTimes.Next(water, new DateTime(2026, 12, 3, 11, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 4, 9, 0, 0), AlarmTimes.Next(water, new DateTime(2026, 12, 3, 21, 0, 0)));
    }

    [Fact]
    public void Done_for_the_day_the_repeats_stop_till_tomorrow()
    {
        var done = new DateOnly(2026, 12, 3);

        var next = AlarmTimes.Next(Water(new(1, new(20, 0))), new DateTime(2026, 12, 3, 12, 30, 0), d => d == done);

        Assert.Equal(new DateTime(2026, 12, 4, 9, 0, 0), next);
    }

    [Fact]
    public void A_repeat_that_ends_before_it_starts_is_not_used()
    {
        Assert.Null(ReminderRepeat.Clean(new(2, new(8, 0)), new TimeOnly(9, 0)));
        Assert.Null(ReminderRepeat.Clean(new(5, new(21, 0)), new TimeOnly(9, 0))); // not one of the choices
        Assert.Equal([new TimeOnly(9, 0)], Water(null).ReminderTimes);
    }
}
