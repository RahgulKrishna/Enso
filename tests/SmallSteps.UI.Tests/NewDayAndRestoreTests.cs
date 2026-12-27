using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>An app left open overnight shows the new day, and a tap never lands on yesterday.</summary>
public class NewDayTests : AppTestContext
{
    public NewDayTests() : base(withSamples: false) { }

    [Fact]
    public async Task Today_moves_to_the_new_day_by_itself()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        Render<DayWatch>();
        var cut = Render<Today>();
        Assert.Equal("Thursday, 3 December", cut.Find(".eyebrow").TextContent);

        Clock.Advance(TimeSpan.FromHours(20));

        cut.WaitForAssertion(() => Assert.Equal("Friday, 4 December", cut.Find(".eyebrow").TextContent));
    }

    [Fact]
    public async Task A_tap_on_a_page_from_yesterday_counts_for_today()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<Today>();
        var yesterday = Store.Today;
        Clock.Advance(TimeSpan.FromHours(20)); // nothing told the page

        await cut.InvokeAsync(() => cut.Find(".tick").Click());

        Assert.True(Store.IsDone(read.Id, yesterday.AddDays(1)));
        Assert.False(Store.IsDone(read.Id, yesterday));
    }

    [Fact]
    public async Task A_past_day_opened_on_purpose_stays_open()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<Today>();
        cut.FindAll(".day")[2].Click(); // Wednesday 2 December

        Clock.Advance(TimeSpan.FromHours(20));
        await cut.InvokeAsync(() => Store.Wake());

        Assert.Equal("Wednesday, 2 December", cut.Find(".eyebrow").TextContent);
    }
}

/// <summary>A backup is checked before it's used, and asks before it replaces anything.</summary>
public class RestoreTests : AppTestContext
{
    public RestoreTests() : base(withSamples: false) { }

    private static void Choose(IRenderedComponent<DataSettings> cut, string json) =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(json, "backup.json"));

    [Theory]
    [InlineData("classic")]
    [InlineData("glass")]
    public async Task Restore_asks_first_and_replaces_only_on_yes(string skin)
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var backup = Store.ExportJson();
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        await Store.SetSkinAsync(skin);
        var cut = Render<DataSettings>();

        Choose(cut, backup);
        cut.WaitForAssertion(() => Assert.Contains("The backup has 1 habit. The 2 habits and history here will be replaced.", cut.Markup));
        Assert.Equal(2, Store.Active.Count);
        cut.FindAll("button").Single(b => b.TextContent == "Cancel").Click();
        Assert.Equal(2, Store.Active.Count);
        Assert.Empty(cut.FindAll("[role=alertdialog]"));

        Choose(cut, backup);
        cut.WaitForElement(".confirm-yes").Click();
        cut.WaitForAssertion(() => Assert.Equal("Read", Store.Active.Single().Name));
        Assert.Contains("Restored from backup.json.", cut.Markup);
    }

    [Theory]
    [InlineData("{\"habits\":[{\"id\":\"a\",\"name\":null}],\"counts\":{}}")]
    [InlineData("{\"habits\":[{\"id\":\"a\",\"name\":\"Read\",\"createdOn\":\"yesterday\"}],\"counts\":{}}")]
    [InlineData("{\"habits\":[null],\"counts\":{}}")]
    [InlineData("{\"habits\":[],\"counts\":{\"2026-12-01\":null}}")]
    [InlineData("{\"habits\": cut off")]
    public async Task A_damaged_backup_says_so_and_changes_nothing(string json)
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<DataSettings>();

        Choose(cut, json);

        cut.WaitForAssertion(() => Assert.Contains("Nothing was changed.", cut.Markup));
        Assert.Equal("Read", Store.Active.Single().Name);
    }

    [Fact]
    public async Task Damaged_saved_data_never_stops_the_app_and_a_copy_is_kept()
    {
        const string damaged = "{\"habits\":[{\"id\":\"a\",\"name\":\"Read\",\"createdOn\":\"yesterday\"}],\"counts\":{}}";
        Browser.Storage["smallsteps.v1"] = damaged;
        var store = new HabitStore(Clock, Browser);

        await store.EnsureLoadedAsync();

        Assert.Empty(store.Active);
        Assert.Equal(damaged, Browser.Storage["smallsteps.damaged"]);
    }
}
