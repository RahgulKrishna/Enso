using SmallSteps.Core;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>The home screen widget's habits: what it shows, and what a tap on it counts.</summary>
public class WidgetBookTests : AppTestContext
{
    // the test clock is Thursday 3 Dec 2026
    private static readonly DateOnly Today = new(2026, 12, 3);

    public WidgetBookTests() : base(withSamples: false) { }

    [Fact]
    public async Task It_shows_what_Today_shows_with_the_habits_to_quit_last()
    {
        await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-12));
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses");
        await Store.AddAsync("Weekend walk", "footprints", null, Habit.Weekends);
        await Store.AddAsync("Read", "book-open", "20 min", Habit.EveryDay);
        await Store.TapAsync(water.Id, Today);

        var rows = WidgetBook.From(Store).On(Today);

        Assert.Equal(["Water", "Read", "No smoking"], rows.Select(r => r.Name));
        Assert.Equal("1 of 8 glasses", rows[0].Hint);
        Assert.Equal("20 min", rows[1].Hint);
        Assert.Equal(12, rows[2].FreeDays);
        Assert.Equal("Today", WidgetBook.TitleText(rows));
    }

    [Fact]
    public async Task It_takes_the_apps_theme_and_says_when_nothing_is_due()
    {
        Assert.Equal("system", WidgetBook.From(Store).Theme);
        await Store.SetThemeAsync("light");
        var book = WidgetBook.From(Store);

        Assert.Equal("light", book.Theme);
        Assert.Equal("Nothing today", WidgetBook.TitleText(book.On(Today)));
        Assert.Equal("Thursday, 3 December", WidgetBook.DateText(Today));
        Assert.Equal("", book.ProgressOn(Today).WeekText);
    }

    [Fact]
    public async Task A_theme_change_reaches_the_widgets()
    {
        var changes = 0;
        Store.Changed += () => changes++; // the phone app draws the widgets again on it

        await Store.SetThemeAsync("dark");

        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task A_tap_counts_one_more_until_done_and_never_undoes()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 2, "glasses");
        var book = WidgetBook.From(Store);

        Assert.True(book.Tap(water.Id, Today));
        Assert.False(book.IsDone(water.Id));
        Assert.True(book.Tap(water.Id, Today));
        Assert.True(book.IsDone(water.Id));
        Assert.False(book.Tap(water.Id, Today)); // done: nothing more
        Assert.True(book.Tap(read.Id, Today));
        Assert.Equal("All done for today", WidgetBook.TitleText(book.On(Today)));
    }

    [Fact]
    public async Task A_new_day_starts_from_zero_even_before_the_app_opens()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Today);
        var book = WidgetBook.From(Store);

        Assert.True(book.On(Today).Single().Done);
        Assert.False(book.On(Today.AddDays(1)).Single().Done);
        Assert.True(book.Tap(read.Id, Today.AddDays(1)));
    }

    [Fact]
    public async Task Habits_to_quit_and_days_off_cannot_be_tapped()
    {
        var quit = await Store.AddQuitAsync("No smoking", "cigarette-off", Today);
        var weekend = await Store.AddAsync("Weekend walk", "footprints", null, Habit.Weekends);
        var book = WidgetBook.From(Store);

        Assert.False(book.Tap(quit.Id, Today));
        Assert.False(book.Tap(weekend.Id, Today));
        Assert.Equal("Nothing today", WidgetBook.TitleText(book.On(Today)));
    }

    [Fact]
    public async Task The_progress_widget_shows_todays_ring_and_a_bar_for_each_day_of_the_week()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 4, "glasses");
        await Store.TapAsync(water.Id, Today); // today: 1 of 4 glasses
        var book = WidgetBook.From(Store);
        book.Past = [new WidgetDay { Day = "2026-12-02", Credit = 1, Scheduled = 2 }]; // Wednesday: 1 of 2

        var p = book.ProgressOn(Today);

        Assert.Equal((0, 2), (p.Done, p.Due));
        Assert.Equal(0.125, p.Part, 3); // a quarter of one of the two
        Assert.Equal(["M", "T", "W", "T", "F", "S", "S"], p.Week.Select(b => b.Letter));
        Assert.True(p.Week[3].IsToday); // Thursday
        Assert.Equal(0.5, p.Week[2].Part!.Value, 3);   // Wednesday: 1 of 2
        Assert.Null(p.Week[4].Part);                    // Friday: still to come
        Assert.Null(p.Week[0].Part);                    // Monday: nothing was due
        Assert.Equal(31, p.WeekPercent);                // (1 + 0.25) of (2 + 2) = 31.25%
    }

    [Fact]
    public async Task On_a_new_day_before_the_app_opens_yesterday_becomes_a_bar()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Today);
        var book = WidgetBook.From(Store);

        var p = book.ProgressOn(Today.AddDays(1)); // Friday

        Assert.Equal(1, p.Week[3].Part!.Value, 3); // Thursday, done
        Assert.Equal((0, 1), (p.Done, p.Due));
        Assert.Equal(50, p.WeekPercent);
    }

    [Fact]
    public async Task The_streak_is_the_longest_run_among_the_habits()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        Assert.Equal("Start a streak", WidgetBook.From(Store).ProgressOn(Today).StreakText);

        await Store.TapAsync(read.Id, Today);

        Assert.Equal("1 day streak", WidgetBook.From(Store).ProgressOn(Today).StreakText);
    }
}
