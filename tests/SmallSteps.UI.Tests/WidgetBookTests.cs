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
        Assert.Equal("0 of 2 done", WidgetBook.CountText(rows));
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
        Assert.Equal("All done", WidgetBook.CountText(book.On(Today)));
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
        Assert.Equal("Nothing today", WidgetBook.CountText(book.On(Today)));
    }
}
