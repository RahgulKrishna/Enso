using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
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
}
