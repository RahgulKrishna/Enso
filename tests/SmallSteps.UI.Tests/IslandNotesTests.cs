using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Components;

namespace SmallSteps.UI.Tests;

/// <summary>The pill at the top of Today: "Drink water added", for a few seconds.</summary>
public class IslandNotesTests : AppTestContext
{
    public IslandNotesTests() : base(withSamples: false) { }

    [Fact]
    public void A_note_left_by_Add_habit_shows_on_the_next_screen()
    {
        Store.Note("droplet", "Drink water added", "h1");

        var cut = Render<IslandNotes>();

        Assert.Equal("Drink water added", cut.Find(".note-text").TextContent);
        Assert.Null(Store.TakeNote()); // shown once
    }

    [Fact]
    public void An_old_note_is_not_shown()
    {
        Store.Note("droplet", "Drink water added");
        Clock.Advance(TimeSpan.FromSeconds(10));

        var cut = Render<IslandNotes>();

        Assert.Empty(cut.FindAll(".island"));
    }

    [Fact]
    public void A_note_shows_while_the_screen_is_open_and_a_tap_opens_the_habit()
    {
        var cut = Render<IslandNotes>();
        Assert.Empty(cut.FindAll(".island"));

        Store.Note("book-open", "Read added", "h2");

        cut.WaitForAssertion(() => Assert.Equal("Read added", cut.Find(".note-text").TextContent));
        cut.Find(".island-in").Click();
        Assert.EndsWith("/habit/h2", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task A_check_in_says_so_in_the_pill_instead_of_an_undo_bar()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);

        await Store.TapAsync(read.Id, Store.Today);
        var note = Store.TakeNote()!;
        Assert.Equal("Read · locked in", note.Text);
        Assert.Equal("book-open", note.Icon); // the habit's own icon, not an emoji
        Assert.Equal("Read", note.Lead); // shown in green, as it was typed
        Assert.True(note.Tick);

        await Store.TapAsync(read.Id, Store.Today); // tapped again: back to not done, no tick
        note = Store.TakeNote()!;
        Assert.Equal("Read · not done yet", note.Text);
        Assert.False(note.Tick);
    }

    [Fact]
    public async Task The_last_habit_of_the_day_says_the_day_is_complete()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var walk = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);

        await Store.TapAsync(read.Id, Store.Today);
        await Store.TapAsync(walk.Id, Store.Today);

        Assert.Equal("All 2 done. Day complete.", Store.TakeNote()!.Text);
    }

    [Fact]
    public async Task A_counted_habit_says_how_far_it_is_and_a_streak_is_named()
    {
        var water = await Store.AddAsync("Drink water", "droplet", null, Habit.EveryDay, target: 8, unit: "glasses");
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Store.Today);
        Clock.Advance(TimeSpan.FromDays(1)); // the next day

        await Store.TapAsync(water.Id, Store.Today);
        Assert.Equal("Drink water · 1 of 8, keep going", Store.TakeNote()!.Text);

        await Store.TapAsync(read.Id, Store.Today);
        Assert.Equal("Read · locked in. 2 days in a row", Store.TakeNote()!.Text);
    }

    [Fact]
    public void A_note_without_a_tick_shows_none()
    {
        Store.Note("", "Read · not done yet", "h1", tick: false);

        var cut = Render<IslandNotes>();

        Assert.Empty(cut.FindAll(".note-tick"));
    }
}
