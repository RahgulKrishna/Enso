using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>Add habit: the name (with its icon), then one sentence to change, then "Added".</summary>
public class AddHabitPageTests : AppTestContext
{
    public AddHabitPageTests() : base(withSamples: false) { }

    private static void Tap(IRenderedComponent<AddHabit> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    /// <summary>Next, word by word, until this word ("count", "days", "time", "remind") is the one asked.</summary>
    internal static void Ask(IRenderedComponent<AddHabit> cut, string word)
    {
        for (var i = 0; i < 4 && cut.FindAll($".tok-{word}.now").Count == 0; i++)
            cut.Find(".g-next").Click();
        Assert.NotEmpty(cut.FindAll($".tok-{word}.now"));
    }

    /// <summary>Next for each word left, then Add habit.</summary>
    internal static void Add(IRenderedComponent<AddHabit> cut)
    {
        while (cut.FindAll(".g-next").Count > 0)
            cut.Find(".g-next").Click();
        cut.Find(".add-btn").Click();
    }

    private static IRenderedComponent<AddHabit> Named(IRenderedComponent<AddHabit> cut, string name)
    {
        cut.Find("#habit-name").Input(name);
        cut.Find("form").Submit();
        return cut;
    }

    private static string Sentence(IRenderedComponent<AddHabit> cut) =>
        string.Join(' ', cut.Find(".sentence").TextContent.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void No_name_says_why_and_stays()
    {
        var cut = Render<AddHabit>();

        cut.Find("form").Submit();

        Assert.Equal("Give your habit a name", cut.Find(".error").TextContent);
        Assert.Empty(cut.FindAll(".sentence"));
    }

    [Fact]
    public void Icons_that_fit_the_name_show_as_it_is_typed()
    {
        var cut = Render<AddHabit>();
        Assert.Empty(cut.FindAll(".icons")); // nothing typed yet

        cut.Find("#habit-name").Input("Cricket");

        Assert.Equal(["Trophy", "Cardio", "Goal", "Timer", "Friends", "Streak"],
            cut.FindAll(".icons .pick[role=radio]").Select(b => b.GetAttribute("aria-label")));
        Assert.Contains("on", cut.FindAll(".icons .pick")[0].ClassList);
    }

    [Fact]
    public void The_icon_picked_on_the_name_screen_is_kept()
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input("Cricket");
        cut.FindAll(".icons .pick").Single(b => b.GetAttribute("aria-label") == "Friends").Click();

        cut.Find("form").Submit();
        Add(cut);

        Assert.Equal("users", Assert.Single(Store.Active).Icon);
    }

    [Fact]
    public void More_shows_every_icon()
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input("Cricket");

        cut.Find(".pick.more").Click();

        Assert.Equal(Icon.HabitIcons.Length, cut.FindAll(".picker .pick").Count);
    }

    [Fact]
    public void The_name_alone_adds_a_habit_once_a_day_every_day()
    {
        var cut = Named(Render<AddHabit>(), "  Cricket  ");

        Assert.Equal("Cricket once a day, every day at 5:00 PM, with a reminder.", Sentence(cut)); // on by default, the web too
        Add(cut);

        var habit = Assert.Single(Store.Active);
        Assert.Equal("Cricket", habit.Name);
        Assert.Equal("trophy", habit.Icon);
        Assert.Equal(1, habit.Target);
        Assert.Equal(7, habit.Days.Count);
        Assert.Equal(new TimeOnly(17, 0), habit.Reminder);
        Assert.Equal(new DateOnly(2026, 12, 3), habit.CreatedOn);
        Assert.Equal(habit.Id, Store.Landing); // Today scrolls to its card
    }

    [Fact]
    public void Each_word_is_confirmed_in_order_before_Add_habit_shows()
    {
        var cut = Named(Render<AddHabit>(), "Cricket");

        Assert.Equal("1 of 4", cut.Find(".step-count").TextContent);
        Assert.Contains("now", cut.Find(".tok-count").ClassList);
        Assert.Equal("span", cut.Find(".tok-days").TagName.ToLowerInvariant()); // still to come: not a button
        Assert.Equal("Next", cut.Find(".add-btn").TextContent.Trim()); // one button: Next until all four are set

        foreach (var (word, question) in new[] { ("days", "Which days?"), ("time", "What time?"), ("remind", "How should it remind you?") })
        {
            cut.Find(".g-next").Click(); // the default counts as an answer
            Assert.Contains("now", cut.Find($".tok-{word}").ClassList);
            Assert.Equal(question, cut.Find(".panel .lab").TextContent);
            Assert.Equal("Next", cut.Find(".add-btn").TextContent.Trim());
        }
        Assert.Contains("done", cut.Find(".tok-count").ClassList);
        cut.Find(".g-next").Click();

        Assert.Empty(cut.FindAll(".panel")); // nothing left to ask, and no note about it
        Assert.Empty(cut.FindAll(".g-next"));
        Assert.Equal("", cut.Find(".step-count").TextContent);
        Assert.Equal("Add habit", cut.Find(".add-btn").TextContent.Trim());
        cut.Find(".tok-days").Click(); // a green word opens its question again
        Assert.Equal("Which days?", cut.Find(".panel .lab").TextContent);
        Assert.Empty(cut.FindAll(".g-next"));
        cut.Find(".add-btn").Click();
        Assert.Single(Store.Active);
    }

    [Fact]
    public void A_word_already_passed_opens_again_before_the_end_and_Next_comes_back()
    {
        var cut = Named(Render<AddHabit>(), "Cricket");
        cut.Find(".g-next").Click(); // count
        cut.Find(".g-next").Click(); // days: now asking the time

        cut.Find(".tok-count").Click(); // "once": change it

        Assert.Equal("How many times a day?", cut.Find(".panel .lab").TextContent);
        Assert.Contains("now", cut.Find(".tok-count").ClassList);
        Assert.Equal("3 of 4", cut.Find(".step-count").TextContent); // still where it was

        cut.Find(".tok-days").Click(); // "every day"
        Assert.Equal("Which days?", cut.Find(".panel .lab").TextContent);

        cut.Find(".g-next").Click(); // back to the word being asked
        Assert.Equal("What time?", cut.Find(".panel .lab").TextContent);
        Assert.Contains("now", cut.Find(".tok-time").ClassList);
        Assert.Equal("span", cut.Find(".tok-remind").TagName.ToLowerInvariant()); // still to come
    }

    [Fact]
    public void A_dot_sets_how_many_times_a_day()
    {
        var cut = Named(Render<AddHabit>(), "Cricket");

        cut.Find("button[aria-label='2 times a day']").Click();

        Assert.StartsWith("Twice", cut.Find(".big").TextContent);
        Assert.Equal("twice", cut.Find(".tok-count").TextContent);
        Assert.Equal(2, cut.FindAll(".dot.on").Count);
        cut.Find("button[aria-label='More']").Click();
        Assert.Equal("3 times", cut.Find(".tok-count").TextContent);
        Add(cut);

        Assert.Equal(3, Assert.Single(Store.Active).Target);
    }

    [Fact]
    public void A_preset_picks_its_days_and_a_day_tapped_after_it_starts_again_with_only_that_day()
    {
        var cut = Named(Render<AddHabit>(), "Cricket");
        Ask(cut, "days");

        Tap(cut, "Weekends");
        Assert.Equal(["Saturday", "Sunday"], cut.FindAll(".day.on").Select(b => b.GetAttribute("aria-label")));
        Assert.Equal("on weekends", cut.Find(".tok-days").TextContent);

        cut.Find(".day[aria-label=Monday]").Click();
        Assert.Equal(["Monday"], cut.FindAll(".day.on").Select(b => b.GetAttribute("aria-label")));
        Assert.Equal("on Mon", cut.Find(".tok-days").TextContent);

        cut.Find(".day[aria-label=Wednesday]").Click(); // the next taps add days
        Assert.Equal("on Mon, Wed", cut.Find(".tok-days").TextContent);
        cut.Find(".day[aria-label=Wednesday]").Click();
        cut.Find(".day[aria-label=Monday]").Click(); // the last day stays
        Assert.Equal("on Mon", cut.Find(".tok-days").TextContent);

        Tap(cut, "Weekdays");
        Assert.Equal(5, cut.FindAll(".day.on").Count);
        Add(cut);
        Assert.True(Assert.Single(Store.Active).Days.SetEquals(Habit.Weekdays));
    }

    [Fact]
    public void An_idea_goes_straight_to_the_sentence_with_its_goal()
    {
        var cut = Render<AddHabit>();

        Tap(cut, "Drink water");

        Assert.Equal("Drink water 8 glasses a day, every day at 9:00 AM, with a reminder.", Sentence(cut));
        Add(cut);
        var habit = Assert.Single(Store.Active);
        Assert.Equal(new ReminderRepeat(1, new(16, 0)), habit.Repeat); // eight glasses: eight reminders, from 9 AM on
        Assert.Equal(8, habit.Target);
        Assert.Equal("glasses", habit.Unit);
        Assert.Equal("droplet", habit.Icon);
    }

    [Fact]
    public void Water_repeats_on_its_own_and_Once_makes_it_one_reminder()
    {
        var cut = Render<AddHabit>();
        Tap(cut, "Drink water");
        Ask(cut, "time");

        Assert.Equal("Drink water 8 glasses a day, every day, every 1 hour, 9:00 AM–4:00 PM, with a reminder.", Sentence(cut));

        cut.FindAll(".panel .seg button").Single(b => b.TextContent == "Once").Click();
        Assert.Equal("Drink water 8 glasses a day, every day at 9:00 AM, with a reminder.", Sentence(cut));
        Add(cut);
        Assert.Null(Assert.Single(Store.Active).Repeat); // the tap on Once is kept
    }

    [Fact]
    public void Repeat_asks_every_few_hours_and_how_many_and_says_when()
    {
        var cut = Render<AddHabit>();
        Named(cut, "Stretch");
        Ask(cut, "time");
        Assert.Equal("Stretch once a day, every day at 7:00 AM, with a reminder.", Sentence(cut));

        cut.FindAll(".panel .seg button").Single(b => b.TextContent == "Repeat").Click();
        cut.FindAll(".panel .chip").Single(b => b.TextContent == "3 hours").Click();
        Assert.Equal("6", cut.Find(".g-ministep b").TextContent); // as many as fit before midnight
        cut.Find("[aria-label='Fewer reminders']").Click();

        Assert.Equal("Stretch once a day, every day, every 3 hours, 7:00 AM–7:00 PM, with a reminder.", Sentence(cut));
        Assert.Equal(["7 AM", "10 AM", "1 PM", "4 PM", "7 PM"], cut.FindAll(".g-rtimes span").Select(s => s.TextContent));
        Assert.Equal("5 reminders, 7 AM to 7 PM. They stop once it's done for the day.", cut.Find(".repeat-help").TextContent);

        Add(cut);
        Assert.Equal(new ReminderRepeat(3, new(19, 0)), Assert.Single(Store.Active).Repeat);
    }

    [Fact]
    public void Back_keeps_what_was_set()
    {
        var cut = Named(Render<AddHabit>(), "Cricket");
        cut.Find("button[aria-label='4 times a day']").Click();

        cut.Find(".back").Click();
        Assert.Equal("Cricket", cut.Find("#habit-name").GetAttribute("value"));
        cut.Find("form").Submit();

        Assert.Equal("4 times", cut.Find(".tok-count").TextContent);
    }

    [Fact]
    public void Androids_back_on_the_sentence_goes_to_the_name()
    {
        var nav = Assert.IsType<Bunit.TestDoubles.BunitNavigationManager>(Services.GetRequiredService<NavigationManager>());
        var cut = Named(Render<AddHabit>(), "Cricket");

        cut.InvokeAsync(() => nav.NavigateTo("summary"));

        Assert.Equal(Bunit.TestDoubles.NavigationState.Prevented, nav.History.First().State);
        Assert.NotNull(cut.Find("#habit-name"));
        cut.InvokeAsync(() => nav.NavigateTo("summary")); // on the name, Back leaves
        Assert.Equal(Bunit.TestDoubles.NavigationState.Succeeded, nav.History.First().State);
    }

    [Fact]
    public void The_web_reminder_says_reminders_need_turning_on()
    {
        var cut = Named(Render<AddHabit>(), "Stretch");
        Ask(cut, "time");
        TimeWheels.Pick(cut, "Time", "07:45");
        Ask(cut, "remind");

        Tap(cut, "Reminder");

        Assert.Contains("Turn on reminders in the You tab", cut.Markup);
        Assert.Equal("Stretch once a day, every day at 7:45 AM, with a reminder.", Sentence(cut));
        Add(cut);
        Assert.Equal(new TimeOnly(7, 45), Store.Active.Single().Reminder);
    }

    [Fact]
    public void The_wheels_pick_the_hour_minutes_and_pm()
    {
        var cut = Named(Render<AddHabit>(), "Workout");
        Ask(cut, "time");
        Assert.Equal("Time: 6:00 PM", cut.Find("button.time-field").GetAttribute("aria-label"));

        TimeWheels.Pick(cut, "Time", "19:19");
        Assert.Equal("Time: 7:19 PM", cut.Find("button.time-field").GetAttribute("aria-label"));
        Ask(cut, "remind");
        Tap(cut, "Reminder");
        Add(cut);

        Assert.Equal(new TimeOnly(19, 19), Store.Active.Single().Reminder);
    }

    [Fact]
    public void Cancel_keeps_the_time_it_had()
    {
        var cut = Named(Render<AddHabit>(), "Workout");
        Ask(cut, "time");
        cut.Find("button.time-field").Click();
        cut.Find(".wheel[aria-label='Hour']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowDown" });

        cut.Find(".tw-cancel").Click();

        Assert.Empty(cut.FindAll(".tw-pop"));
        Assert.Equal("Time: 6:00 PM", cut.Find("button.time-field").GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData(0, 0, "12:00 AM")]
    [InlineData(9, 5, "9:05 AM")]
    [InlineData(12, 30, "12:30 PM")]
    [InlineData(21, 0, "9:00 PM")]
    public void Times_read_with_am_and_pm(int hour, int minute, string text) =>
        Assert.Equal(text, TimeField.Text(new TimeOnly(hour, minute)));

    [Fact]
    public void Adding_goes_to_Today_and_Back_does_not_return_to_the_form()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = Named(Render<AddHabit>(), "Read");

        Add(cut);

        var history = Assert.IsType<Bunit.TestDoubles.BunitNavigationManager>(nav).History;
        Assert.True(history.First().Options.ReplaceHistoryEntry);
        Assert.Equal("http://localhost/", nav.Uri);
    }
}

/// <summary>Add habit on the phone: a reminder is on from the start, as a notification or an alarm.</summary>
public class AddHabitPhoneTests : AppTestContext
{
    private readonly FakePhoneAlarms phone = new();

    public AddHabitPhoneTests() : base(withSamples: false) => Services.AddSingleton<IPhoneAlarms>(phone);

    private static void Tap(IRenderedComponent<AddHabit> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    /// <summary>Next, word by word, until this word ("count", "days", "time", "remind") is the one asked.</summary>
    internal static void Ask(IRenderedComponent<AddHabit> cut, string word)
    {
        for (var i = 0; i < 4 && cut.FindAll($".tok-{word}.now").Count == 0; i++)
            cut.Find(".g-next").Click();
        Assert.NotEmpty(cut.FindAll($".tok-{word}.now"));
    }

    /// <summary>Next for each word left, then Add habit.</summary>
    internal static void Add(IRenderedComponent<AddHabit> cut)
    {
        while (cut.FindAll(".g-next").Count > 0)
            cut.Find(".g-next").Click();
        cut.Find(".add-btn").Click();
    }

    private static IRenderedComponent<AddHabit> Named(IRenderedComponent<AddHabit> cut, string name)
    {
        cut.Find("#habit-name").Input(name);
        cut.Find("form").Submit();
        return cut;
    }

    [Fact]
    public void A_walk_starts_with_a_7_00_alarm_5_min_before()
    {
        var cut = Named(Render<AddHabit>(), "Walk");

        Assert.Equal("7:00 AM", cut.Find(".tok-time").TextContent);
        Assert.Equal("an alarm 5 min before", cut.Find(".tok-remind").TextContent);
        Add(cut);

        var habit = Store.Active.Single();
        Assert.Equal(new TimeOnly(7, 0), habit.Reminder);
        Assert.Equal(5, habit.RemindBefore);
        Assert.True(habit.Alarm);
    }

    [Fact]
    public void The_reminder_can_ask_early_and_ring_like_an_alarm()
    {
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "time");
        TimeWheels.Pick(cut, "Time", "07:00");
        Ask(cut, "remind");

        cut.FindAll(".seg.four button").Single(b => b.TextContent == "5 min").Click();
        Tap(cut, "Alarm");

        Assert.Contains("Rings at 6:55 AM on every day", cut.Find(".help").TextContent);
        Assert.Equal("an alarm 5 min before", cut.Find(".tok-remind").TextContent);
        Add(cut);
        var habit = Store.Active.Single();
        Assert.Equal(5, habit.RemindBefore);
        Assert.True(habit.Alarm);
    }

    [Fact]
    public void The_help_says_when_the_reminder_really_comes()
    {
        // the test clock is 9:41
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "time");
        TimeWheels.Pick(cut, "Time", "09:45");
        Ask(cut, "remind");
        Assert.Contains("Next: today, 9:45 AM.", cut.Find(".help").TextContent);

        cut.Find(".g-next").Click(); // all four set: a green word opens its question again
        cut.Find(".tok-time").Click();
        TimeWheels.Pick(cut, "Time", "09:41");
        cut.Find(".tok-remind").Click(); // opened again
        Assert.Contains("9:41 AM has passed today, so next: tomorrow.", cut.Find(".help").TextContent);
    }

    [Fact]
    public void No_reminder_saves_none()
    {
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "remind");

        Tap(cut, "No reminder");
        Add(cut);

        Assert.Null(Store.Active.Single().Reminder);
    }

    [Fact]
    public void A_reminder_asks_for_notifications_and_offers_settings_if_refused()
    {
        phone.NotificationsAllowed = false;
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "remind");

        Tap(cut, "Notification");
        Assert.Equal(1, phone.Asked);

        cut.Find(".allow").Click();
        Assert.Equal([PhoneSetting.Notifications], phone.Opened);
    }

    [Fact]
    public void Adding_with_a_reminder_asks_for_notifications_once()
    {
        phone.NotificationsAllowed = false;
        var cut = Named(Render<AddHabit>(), "Read");

        Add(cut);

        Assert.Equal(1, phone.Asked);
        Assert.Single(Store.Active); // added either way
    }

    [Fact]
    public void An_alarm_offers_the_full_screen_setting_when_it_is_off()
    {
        phone.FullScreenAllowed = false;
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "remind");

        Tap(cut, "Alarm");

        Assert.Equal("Allow full-screen alarms", cut.Find(".allow").TextContent);
    }

    [Fact]
    public void An_alarm_offers_over_other_apps_when_it_is_off()
    {
        phone.OverAppsAllowed = false;
        var cut = Named(Render<AddHabit>(), "Read");
        Ask(cut, "remind");
        Tap(cut, "Alarm");

        cut.Find(".allow").Click();

        Assert.Equal([PhoneSetting.OverApps], phone.Opened);
    }
}

public class HabitGuessTests
{
    [Theory]
    [InlineData("Cricket", "trophy")]
    [InlineData("Morning walk", "footprints")]
    [InlineData("walking", "footprints")]
    [InlineData("Drink water", "droplet")]
    [InlineData("Reading", "book-open")]
    [InlineData("Push-ups", "dumbbell")]
    [InlineData("Play guitar", "music")]
    [InlineData("No smoking", "cigarette-off")]
    [InlineData("Call mom", "phone")]
    [InlineData("Less Instagram", "smartphone-off")]
    [InlineData("Something else", "sparkles")]
    public void The_name_picks_the_icons(string name, string first) =>
        Assert.Equal(first, HabitGuess.For(name).Icons[0]);

    [Fact]
    public void Every_guessed_icon_is_one_the_app_has()
    {
        var names = new[]
        {
            "smoke", "beer", "water", "walk", "run", "bike", "swim", "gym", "yoga", "meditate", "sleep", "wake", "vitamin",
            "fruit", "eat", "coffee", "drink", "read", "spanish", "study", "code", "journal", "phone", "call", "cricket",
            "music", "podcast", "draw", "photo", "save money", "clean", "plan", "dog", "garden", "chess", "smile", "xyz",
        };
        foreach (var guess in names.Select(HabitGuess.For))
        {
            Assert.Equal(6, guess.Icons.Count);
            Assert.All(guess.Icons, i => Assert.Contains(i, Icon.HabitIcons));
        }
    }

    [Fact]
    public void Water_counts_glasses_and_the_gym_is_on_weekdays()
    {
        var water = HabitGuess.For("Drink water");
        Assert.Equal((8, "glasses"), (water.Target, water.Unit));
        Assert.True(HabitGuess.For("Gym").Days.SetEquals(Habit.Weekdays));
        Assert.Equal(new TimeOnly(22, 30), HabitGuess.For("Sleep early").Time);
    }
}
