using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>The look back at last week, "Up next", and the chip on a day without a run.</summary>
public class WeeklyRecapTests : AppTestContext
{
    public WeeklyRecapTests() : base(withSamples: false) { }

    /// <summary>Thu 3 to Sun 6 Dec: Read on three of the four days, Gym on all; then it's Monday the 7th.</summary>
    private async Task ToMondayAsync()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var gym = await Store.AddAsync("Gym", "dumbbell", null, Habit.EveryDay);
        for (var i = 0; i < 4; i++)
        {
            if (i != 2)
                await Store.TapAsync(read.Id, Store.Today);
            await Store.TapAsync(gym.Id, Store.Today);
            Clock.Advance(TimeSpan.FromDays(1));
        }
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("glass")]
    public async Task On_monday_today_looks_back_at_last_week_until_its_closed(string skin)
    {
        await Store.SetSkinAsync(skin);
        await ToMondayAsync();

        var cut = Render<Today>();
        var card = cut.Find(".recap");

        Assert.Contains("30 November – 6 December", card.TextContent);
        Assert.Contains("88%", card.TextContent); // 7 of 8
        Assert.Contains("7 of 8 done", card.TextContent);
        Assert.Contains("3 of 4", card.TextContent); // perfect days
        Assert.Contains("Sat", card.TextContent); // the day Read was missed
        Assert.Equal(7, card.QuerySelectorAll(".recap-bars > span").Length);

        cut.Find(".recap-x").Click();
        Assert.Empty(cut.FindAll(".recap"));
        Assert.Empty(Render<Today>().FindAll(".recap"));
    }

    [Fact]
    public async Task No_look_back_on_other_days()
    {
        await ToMondayAsync();
        Clock.Advance(TimeSpan.FromDays(1));
        Assert.Empty(Render<Today>().FindAll(".recap"));
    }

    [Fact]
    public async Task Up_next_opens_the_habit_and_progress_once_all_is_done()
    {
        await Store.SetSkinAsync("glass");
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<Today>();
        Assert.Equal($"habit/{read.Id}", cut.Find(".g-up").GetAttribute("href"));

        await cut.InvokeAsync(() => Store.TapAsync(read.Id, Store.Today));
        Assert.Equal("summary", cut.Find(".g-up").GetAttribute("href"));
    }

    [Fact]
    public async Task The_chip_never_says_0_days()
    {
        await Store.SetSkinAsync("glass");
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        Assert.Equal("Start today", Render<Today>().Find(".g-pchip").TextContent.Trim());

        await Store.TapAsync(read.Id, Store.Today);
        Clock.Advance(TimeSpan.FromDays(2)); // a day missed
        Assert.Equal("Best run 1", Render<Today>().Find(".g-pchip").TextContent.Trim());
    }
}

/// <summary>"Later today" on the alarm screen.</summary>
public class LaterTodayTests
{
    private static readonly Habit Read = new("a", "Read", "book-open", null, Habit.EveryDay, new DateOnly(2026, 12, 1));

    [Theory]
    [InlineData("07:00", "10:00")]
    [InlineData("07:10", "10:30")]
    [InlineData("18:45", "21:30")] // three hours on would be late
    [InlineData("20:45", "22:00")] // evening: an hour on
    [InlineData("21:30", "22:30")]
    [InlineData("22:45", null)] // too late for today
    [InlineData("00:20", null)]
    public void It_comes_at_a_sensible_time(string now, string? expected)
    {
        var day = new DateOnly(2026, 12, 3);
        var at = AlarmText.Later(Read, day.ToDateTime(TimeOnly.Parse(now)));
        Assert.Equal(expected is null ? null : day.ToDateTime(TimeOnly.Parse(expected)), at);
    }

    [Fact]
    public void A_repeating_reminder_comes_again_anyway() =>
        Assert.Null(AlarmText.Later(Read with { Reminder = new(9, 0), Repeat = new(2, new TimeOnly(21, 0)) }, new DateTime(2026, 12, 3, 9, 0, 0)));

    [Fact]
    public void Its_words_say_when_and_the_phone_can_set_it_again()
    {
        var now = new DateTime(2026, 12, 3, 7, 0, 0);
        Assert.Equal("Later today · 10:00 AM", AlarmText.LaterButton(now.AddHours(3)));
        Assert.Equal(new AlarmReply("Later today", "Read · 10:00 AM"), AlarmText.PutOff(Read, now.AddHours(3)));

        var log = new ReminderLog();
        log.Rang(Read, now, now);
        Assert.Null(log.SnoozedUntil("a", now));
        log.Snoozed("a", 180, now);
        Assert.Equal(now.AddHours(3), log.SnoozedUntil("a", now.AddHours(1)));
        Assert.Null(log.SnoozedUntil("a", now.AddHours(4)));
        log.Answered("a", true, now.AddHours(1));
        Assert.Null(log.SnoozedUntil("a", now.AddHours(1)));
    }
}
