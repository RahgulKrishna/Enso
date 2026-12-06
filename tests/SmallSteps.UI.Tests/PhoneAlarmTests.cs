using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>Stands in for the Android app's alarms.</summary>
public sealed class FakePhoneAlarms : IPhoneAlarms
{
    public AlarmBook? Book { get; private set; }
    public bool NotificationsAllowed { get; set; } = true;
    public bool FullScreenAllowed { get; set; } = true;
    public bool OverAppsAllowed { get; set; } = true;
    public bool BatteryAllowed { get; set; } = true;
    public bool NeedsAutostart { get; set; }
    public int Asked { get; private set; }
    public List<PhoneSetting> Opened { get; } = [];

    public void Set(AlarmBook book) => Book = book;

    public Task<bool> AllowNotificationsAsync()
    {
        Asked++;
        return Task.FromResult(NotificationsAllowed);
    }

    public void OpenSettings(PhoneSetting setting) => Opened.Add(setting);

    public event Action? Changed;
    public void Change() => Changed?.Invoke();
    public event Action? Rang;
    public AlarmOpened? Ringing { get; set; }
    public AlarmOpened? TakeRinging() => Ringing;
    public void Ring() => Rang?.Invoke();
    public void Stop(string habitId) { }
    public void Snooze(string habitId, int minutes) { }
    public void Leave() { }
    public PhoneAlarmStatus State { get; set; } = new(null, null, null, true);
    public PhoneAlarmStatus Status() => State;
    public List<bool> Tests { get; } = [];
    public void Test(bool alarm) => Tests.Add(alarm);
    public void Report(string problem) { }
}

public class AlarmBookTests : AppTestContext
{
    public AlarmBookTests() : base(withSamples: false) { }

    [Fact]
    public async Task Book_has_habits_with_a_reminder_and_what_is_done_today()
    {
        var read = await Store.AddAsync("Read", "book-open", "20 min", Habit.EveryDay, reminder: new(19, 0), remindBefore: 5, alarm: true);
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Store.Today);

        var book = AlarmBook.From(Store);

        var saved = Assert.Single(book.Habits);
        Assert.Equal(5, saved.RemindBefore);
        Assert.True(saved.Alarm);
        Assert.Equal(["2026-12-03"], book.Done[read.Id]);
        Assert.Equal(1, book.Streaks[read.Id]);
        // done today, so the next one is tomorrow, 5 minutes early
        Assert.Equal(new DateTime(2026, 12, 4, 18, 55, 0), book.Next(read.Id, new DateTime(2026, 12, 3, 9, 41, 0)));
    }

    [Fact]
    public async Task Book_survives_saving_on_the_phone()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(7, 0), remindBefore: 15);

        var json = JsonSerializer.Serialize(AlarmBook.From(Store), AlarmBookJson.Default.AlarmBook);
        var copy = JsonSerializer.Deserialize(json, AlarmBookJson.Default.AlarmBook)!;

        Assert.Equal(15, copy.Find(read.Id)!.RemindBefore);
        Assert.Equal(new TimeOnly(7, 0), copy.Find(read.Id)!.Reminder);
    }

    [Fact]
    public async Task Before_and_style_are_saved_with_the_habit()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(7, 0), remindBefore: 30, alarm: true);

        var copy = HabitStore.Parse(Store.ExportJson())!.Habits.Single().ToHabit();

        Assert.Equal(30, copy.RemindBefore);
        Assert.True(copy.Alarm);
        Assert.Equal(30, Store.Get(h.Id)!.RemindBefore);
    }

    [Fact]
    public async Task An_odd_before_value_falls_back_to_on_time()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(7, 0), remindBefore: 7);

        Assert.Equal(0, Store.Get(h.Id)!.RemindBefore);
    }
}

public class AlarmTextTests
{
    [Theory]
    [InlineData("Read", "Time to read")]
    [InlineData("Drink water", "Time to drink water")]
    [InlineData("Gym", "Time for Gym")]
    public void Title_reads_naturally(string name, string expected) => Assert.Equal(expected, AlarmText.Title(name));

    [Fact]
    public void When_says_how_long_until_the_habit()
    {
        Assert.Equal("in 5 min · 7:00", AlarmText.When(new(7, 0), new DateTime(2026, 12, 3, 6, 55, 0)));
        Assert.Equal("7:00", AlarmText.When(new(7, 0), new DateTime(2026, 12, 3, 7, 0, 0)));
        Assert.Equal("in 2 min · 12:42", AlarmText.When(new(12, 42), new DateTime(2026, 12, 3, 12, 40, 0)));
        Assert.Equal("18:30", AlarmText.Clock(new(18, 30)));
    }

    [Fact]
    public void Detail_joins_the_note_and_the_streak()
    {
        Assert.Equal("20 min · 12-day streak", AlarmText.Detail("20 min", 12));
        Assert.Equal("20 min", AlarmText.Detail("20 min", 0));
        Assert.Equal("", AlarmText.Detail(null, 0));
    }
}

public class AlarmScreenTests : BunitContext
{
    private static readonly Habit Read = new("h1", "Read", "book-open", "20 min", Habit.EveryDay, new(2026, 11, 1),
        Reminder: new(7, 0), RemindBefore: 5, Alarm: true);

    private IRenderedComponent<AlarmScreen> Show(List<string> said) => Render<AlarmScreen>(p => p
        .Add(x => x.Habit, Read)
        .Add(x => x.Streak, 12)
        .Add(x => x.Now, new DateTime(2026, 12, 3, 6, 55, 0))
        .Add(x => x.OnWill, () => said.Add("will"))
        .Add(x => x.OnNotToday, () => said.Add("not today"))
        .Add(x => x.OnSnooze, (int m) => said.Add($"snooze {m}")));

    [Fact]
    public void Shows_the_time_the_habit_and_the_choices()
    {
        var cut = Show([]);

        Assert.Equal("6:55", cut.Find(".al-now").TextContent);
        Assert.Equal("in 5 min · 7:00", cut.Find(".al-when").TextContent);
        Assert.Equal("Time to read", cut.Find(".al-title").TextContent);
        Assert.Equal("20 min · 12-day streak", cut.Find(".al-detail").TextContent);
        Assert.Equal(["5 min", "10 min", "15 min"], cut.FindAll(".al-chip").Select(c => c.TextContent));
        Assert.Contains("Remind me in", cut.Find(".al-later").TextContent);
    }

    [Fact]
    public void Sliding_right_says_I_will_and_left_says_not_today()
    {
        var said = new List<string>();
        var cut = Show(said);
        var track = cut.Find(".al-track");

        track.PointerDown(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 200 });
        track.PointerMove(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 300 });
        track.PointerUp(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 300 });

        track.PointerDown(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 200 });
        track.PointerUp(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 100 });

        // a short slide does nothing: it springs back
        track.PointerDown(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 200 });
        track.PointerUp(new Microsoft.AspNetCore.Components.Web.PointerEventArgs { ClientX = 240 });

        Assert.Equal(["will", "not today"], said);
    }

    [Fact]
    public void Tapping_a_time_snoozes_and_the_labels_answer_too()
    {
        var said = new List<string>();
        var cut = Show(said);

        cut.FindAll(".al-chip")[1].Click();
        cut.Find(".al-yes").Click();
        cut.Find(".al-no").Click();

        Assert.Equal(["snooze 10", "will", "not today"], said);
    }
}

public class EditHabitPhoneTests : AppTestContext
{
    private readonly FakePhoneAlarms phone = new();

    public EditHabitPhoneTests() : base(withSamples: false) => Services.AddSingleton<IPhoneAlarms>(phone);

    [Fact]
    public void On_the_phone_a_reminder_can_ask_early_and_ring_like_an_alarm()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Read");
        cut.Find(".remind-toggle input").Change(true);
        cut.Find("input.time").Change("07:00");

        cut.FindAll(".seg.four button").Single(b => b.TextContent == "5 min").Click();
        cut.FindAll("button").Single(b => b.TextContent == "Alarm").Click();

        Assert.Contains("Rings at 6:55 on every day", cut.Find(".help").TextContent);
        cut.Find("form").Submit();

        var habit = Store.Active.Single();
        Assert.Equal(5, habit.RemindBefore);
        Assert.True(habit.Alarm);
    }

    [Fact]
    public void Turning_on_a_reminder_asks_for_notifications_and_offers_settings_if_refused()
    {
        phone.NotificationsAllowed = false;
        var cut = Render<EditHabit>();

        cut.Find(".remind-toggle input").Change(true);
        Assert.Equal(1, phone.Asked);

        cut.Find(".allow").Click();
        Assert.Equal([PhoneSetting.Notifications], phone.Opened);
    }

    [Fact]
    public void Alarm_style_offers_the_full_screen_setting_when_it_is_off()
    {
        phone.FullScreenAllowed = false;
        var cut = Render<EditHabit>();
        cut.Find(".remind-toggle input").Change(true);
        cut.FindAll("button").Single(b => b.TextContent == "Alarm").Click();

        Assert.Equal("Allow full-screen alarms", cut.Find(".allow").TextContent);
    }

    [Fact]
    public void Alarm_style_offers_over_other_apps_when_it_is_off()
    {
        phone.OverAppsAllowed = false;
        var cut = Render<EditHabit>();
        cut.Find(".remind-toggle input").Change(true);
        cut.FindAll("button").Single(b => b.TextContent == "Alarm").Click();

        cut.Find(".allow").Click();
        Assert.Equal([PhoneSetting.OverApps], phone.Opened);
    }

    [Fact]
    public void Settings_shows_the_phones_permissions_and_each_row_opens_its_setting()
    {
        phone.NotificationsAllowed = false;
        phone.OverAppsAllowed = false;
        var cut = Render<Settings>();

        Assert.Contains("Allow", cut.Find(".phone-notify").TextContent);
        Assert.Contains("On", cut.Find(".phone-fullscreen").TextContent);
        Assert.Contains("Allow", cut.Find(".phone-overapps").TextContent);
        Assert.DoesNotContain("Habit reminders", cut.Markup);

        // turned on in the phone's settings, then back to the app
        phone.NotificationsAllowed = true;
        phone.Change();
        cut.WaitForAssertion(() => Assert.Contains("On", cut.Find(".phone-notify").TextContent));

        // allowed rows still open the phone's setting, to turn it off
        cut.Find(".phone-notify").Click();
        cut.Find(".phone-fullscreen").Click();
        Assert.Equal([PhoneSetting.Notifications, PhoneSetting.FullScreen], phone.Opened);
    }

    [Fact]
    public void Settings_asks_for_no_battery_limits_and_on_Xiaomi_for_Autostart()
    {
        phone.BatteryAllowed = false;
        var cut = Render<Settings>();

        Assert.Contains("Allow", cut.Find(".phone-battery").TextContent);
        Assert.Empty(cut.FindAll(".phone-autostart"));
        Assert.Empty(cut.FindAll(".phone-xiaomi"));
        cut.Find(".phone-battery").Click();

        // Xiaomi stops an app swiped away in Recent apps: it needs Autostart, and the app locked there
        phone.NeedsAutostart = true;
        phone.BatteryAllowed = true;
        phone.Change();
        cut.WaitForAssertion(() => Assert.Contains("On", cut.Find(".phone-battery").TextContent));
        Assert.Contains("tap the lock", cut.Find(".phone-xiaomi").TextContent);
        cut.Find(".phone-autostart").Click();
        Assert.Equal([PhoneSetting.Battery, PhoneSetting.Autostart], phone.Opened);
    }

    [Fact]
    public void Settings_shows_the_reminder_log()
    {
        phone.State = new(null, null, null, true, ["6 Dec 14:12:00 went off: RING Read", "now: exact ok"]);
        var cut = Render<Settings>();

        Assert.Equal(["6 Dec 14:12:00 went off: RING Read", "now: exact ok"], cut.FindAll(".phone-log li").Select(li => li.TextContent));
    }

    [Fact]
    public void Settings_shows_the_next_and_last_reminder_a_problem_and_can_test()
    {
        phone.State = new("Read · today 18:55", "Walk, shown · 6 Dec 12:42", "Saved reminders didn't have Cycle (6 Dec 12:45)", false);
        var cut = Render<Settings>();

        Assert.Contains("Read · today 18:55", cut.Find(".phone-next").TextContent);
        Assert.Contains("Walk, shown", cut.Find(".phone-last").TextContent);
        Assert.Contains("didn't have Cycle", cut.Find(".phone-problem").TextContent);
        Assert.Contains("a few minutes late", cut.Markup);

        cut.Find(".phone-test").Click();
        Assert.Equal([true], phone.Tests);
        Assert.Contains("Rings at", cut.Markup);
    }

    [Fact]
    public async Task A_habit_done_today_says_the_next_reminder_is_tomorrow()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(19, 0), alarm: true);
        await Store.TapAsync(read.Id, Store.Today); // e.g. "I will" on an earlier alarm

        var cut = Render<EditHabit>(p => p.Add(x => x.Id, read.Id));

        Assert.Contains("Done today, so next: tomorrow, 19:00.", cut.Find(".help").TextContent);
    }

    [Fact]
    public void The_help_says_when_the_reminder_really_comes()
    {
        // the test clock is 9:41
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Read");
        cut.Find(".remind-toggle input").Change(true);

        cut.Find("input.time").Change("09:45");
        Assert.Contains("Next: today, 9:45.", cut.Find(".help").TextContent);

        cut.Find("input.time").Change("09:41");
        Assert.Contains("9:41 has passed today, so next: tomorrow.", cut.Find(".help").TextContent);
    }

    [Fact]
    public void After_saving_Back_does_not_return_to_the_form()
    {
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Read");
        cut.Find("form").Submit();

        var history = Assert.IsType<Bunit.TestDoubles.BunitNavigationManager>(nav).History;
        Assert.True(history.First().Options.ReplaceHistoryEntry);
    }
}
