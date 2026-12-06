using Bunit;
using SmallSteps.UI.Pages;

namespace SmallSteps.UI.Tests;

public class EditHabitTests : AppTestContext
{
    public EditHabitTests() : base(withSamples: false) { }

    [Fact]
    public void Empty_name_shows_error_and_saves_nothing()
    {
        var cut = Render<EditHabit>();

        cut.Find("form").Submit();

        Assert.Equal("Give your habit a name.", cut.Find(".error").TextContent);
        Assert.Equal("Give your habit a name.", cut.Find(".save-hint").TextContent); // also by the button, which may be far below
        Assert.Empty(Store.Active);
    }

    [Fact]
    public void No_days_shows_error()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Stretch");
        for (var i = 0; i < 7; i++)
            cut.FindAll("button.day")[i].Click(); // all seven start selected; turn them off

        cut.Find("form").Submit();

        Assert.Equal("Pick at least one day.", cut.Find(".error").TextContent);
        Assert.Empty(Store.Active);
    }

    [Fact]
    public void Valid_form_adds_habit()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("  Stretch  ");
        cut.FindAll("button.pick").First(b => b.GetAttribute("aria-label") == "Leaf").Click();

        cut.Find("form").Submit();

        var habit = Assert.Single(Store.Active);
        Assert.Equal("Stretch", habit.Name);
        Assert.Equal("leaf", habit.Icon);
        Assert.Equal(7, habit.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 3), habit.CreatedOn);
    }

    [Fact]
    public async Task Edit_updates_existing_habit()
    {
        var added = await Store.AddAsync("Read", "book-open", null, Core.Habit.EveryDay);
        var cut = Render<EditHabit>(p => p.Add(x => x.Id, added.Id));
        cut.Find("input").Input("Read more");

        cut.Find("form").Submit();

        Assert.Equal("Read more", Store.Get(added.Id)!.Name);
    }
}

public class SummaryPageTests : AppTestContext
{
    [Fact]
    public void Shows_period_switch_and_results()
    {
        var cut = Render<Summary>();

        Assert.Equal(["7D", "30D", "3M", "1Y"], cut.FindAll(".seg button").Select(b => b.TextContent));
        Assert.Contains("on", cut.FindAll(".seg button")[1].ClassList); // 30D by default
        Assert.EndsWith("%", cut.Find(".donut .label").TextContent);
        Assert.Equal(6, cut.FindAll("a.hb").Count);
        Assert.NotNull(cut.Find(".line-chart path.line"));
        Assert.Equal(6, cut.FindAll(".legend li").Count);
        Assert.Equal(100, cut.FindAll(".legend .lp").Sum(e => int.Parse(e.TextContent.TrimEnd('%'))));
        Assert.Equal(7, cut.FindAll(".wk > div").Count);
        Assert.Empty(cut.FindAll(".mrow")); // months only for 3M and 1Y
    }

    [Fact]
    public void Three_months_adds_month_rows()
    {
        var cut = Render<Summary>();

        cut.FindAll(".seg button")[2].Click();

        Assert.NotEmpty(cut.FindAll(".mrow"));
        Assert.Contains("Sep", cut.Markup);
    }
}

public class SummaryEmptyTests : AppTestContext
{
    public SummaryEmptyTests() : base(withSamples: false) { }

    [Fact]
    public void Empty_state_when_no_habits()
    {
        var cut = Render<Summary>();

        Assert.Contains("Add a habit", cut.Find(".empty").TextContent);
    }
}

public class SettingsPageTests : AppTestContext
{
    [Fact]
    public void Theme_choice_is_applied_and_saved()
    {
        var cut = Render<AppearanceSettings>();

        cut.FindAll("[role=radio]")[2].Click(); // Dark

        Assert.Equal("dark", Browser.Theme);
        Assert.Equal("dark", Store.Theme);
        Assert.Contains("\"theme\":\"dark\"", Browser.Storage["smallsteps.v1"]);
    }

    [Fact]
    public void Export_downloads_csv()
    {
        var cut = Render<DataSettings>();

        cut.FindAll("button.it").Single(b => b.TextContent.Contains("Export as CSV")).Click();

        Assert.NotNull(Browser.LastDownload);
        Assert.StartsWith("date,habit,count,goal,done\n", Browser.LastDownload!.Value.Text);
        Assert.Equal("enso-2026-12-03.csv", Browser.LastDownload.Value.Name);
    }

    [Fact]
    public void Erase_asks_first_then_clears()
    {
        var cut = Render<DataSettings>();

        cut.Find("button.it.danger").Click();
        Assert.NotEmpty(Store.Active); // nothing erased yet

        cut.Find(".confirm .confirm-yes").Click();
        Assert.Empty(Store.Active);
    }
}
