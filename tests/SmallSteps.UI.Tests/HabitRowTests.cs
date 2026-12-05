using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Components;

namespace SmallSteps.UI.Tests;

public class HabitRowTests : BunitContext
{
    private static readonly Habit Read =
        new("read", "Read", "book-open", "20 min", Habit.EveryDay, new DateOnly(2026, 1, 1));

    [Fact]
    public void Shows_name_hint_and_state()
    {
        var cut = Render<HabitRow>(p => p
            .Add(x => x.Habit, Read)
            .Add(x => x.Done, true)
            .Add(x => x.Hint, "20 min · 12 day streak"));

        Assert.Contains("done", cut.Find(".row").ClassList);
        Assert.Equal("true", cut.Find("button.tick").GetAttribute("aria-pressed"));
        Assert.Equal("Read", cut.Find(".name").TextContent);
        Assert.Equal("20 min · 12 day streak", cut.Find(".hint").TextContent);
    }

    [Fact]
    public void Tick_raises_toggle()
    {
        var toggled = 0;
        var cut = Render<HabitRow>(p => p
            .Add(x => x.Habit, Read)
            .Add(x => x.OnToggle, () => toggled++));

        cut.Find("button.tick").Click();

        Assert.Equal(1, toggled);
    }

    [Fact]
    public void Hint_is_omitted_when_empty()
    {
        var cut = Render<HabitRow>(p => p.Add(x => x.Habit, Read));

        Assert.Empty(cut.FindAll(".hint"));
    }
}
