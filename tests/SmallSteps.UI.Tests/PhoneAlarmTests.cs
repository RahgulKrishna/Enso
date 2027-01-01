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
    public bool HasLockScreenSwitch { get; set; }
    public bool? LockScreenAllowed { get; set; }
    public int Asked { get; private set; }
    public List<PhoneSetting> Opened { get; } = [];

    public void Set(AlarmBook book) => Book = book;

    public Task<bool> AllowNotificationsAsync()
    {
        Asked++;
        return Task.FromResult(NotificationsAllowed);
    }

    public void OpenSettings(PhoneSetting setting) => Opened.Add(setting);
    public bool WasOpened(PhoneSetting setting) => Opened.Contains(setting);

    public event Action? Changed;
    public void Change() => Changed?.Invoke();
    public event Action? MarkedDone;
    public List<AlarmDone> Done { get; } = [];

    /// <summary>"I will" on the alarm screen or in the notification, while the app runs or not.</summary>
    public void MarkDone(string habitId, DateOnly day)
    {
        Done.Add(new(habitId, day));
        MarkedDone?.Invoke();
    }

    public IReadOnlyList<AlarmDone> TakeDone()
    {
        var done = Done.ToList();
        Done.Clear();
        return done;
    }

    public ReminderLog Log { get; set; } = new();
    public ReminderLog History() => Log;
    public int Forgotten { get; private set; }
    public void Forget()
    {
        Forgotten++;
        Log = new();
    }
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
        Assert.Equal(1, book.StreakOn(read.Id, Store.Today));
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
    public async Task The_alarm_screen_gets_the_chosen_style_answer_and_colour()
    {
        var first = AlarmBook.From(Store).Look!;
        Assert.Equal(("poster", "slide", "shu"), (first.Style, first.Answer, first.Colour));

        await Store.SetAlarmStyleAsync("enso");
        await Store.SetAlarmAnswerAsync("buttons");
        await Store.SetAlarmColourAsync("green");

        var json = JsonSerializer.Serialize(AlarmBook.From(Store), AlarmBookJson.Default.AlarmBook);
        var look = JsonSerializer.Deserialize(json, AlarmBookJson.Default.AlarmBook)!.Look!;

        Assert.Equal(("enso", "buttons", "green"), (look.Style, look.Answer, look.Colour));
        Assert.Equal("Green", AlarmColours.Of(look.Colour).Name);
        Assert.Equal("Vermilion", AlarmColours.Of("indigo").Name); // a colour from an older version
        Assert.Equal(["Vermilion", "Rose", "White", "Green", "Plum"], AlarmColours.All.Select(c => c.Name));
    }

    [Fact]
    public void The_alarm_screen_page_changes_the_screen_shown_and_keeps_the_choice()
    {
        var cut = Render<AlarmSettings>();
        Assert.Equal("You need to", cut.Find(".ap-lead").TextContent);
        Assert.NotEmpty(cut.FindAll(".ap-poster .ap-slider"));

        cut.Find(".style-sentence").Click();
        Assert.Equal("It’s 9:30. You need to Read.", string.Join(' ', cut.FindAll(".ap-sentence .ap-big > span").Select(l => l.TextContent)));

        cut.Find(".style-full").Click();
        cut.Find(".answer-buttons").Click();
        cut.Find(".col-plum").Click();

        Assert.NotEmpty(cut.FindAll(".ap-full .ap-round"));
        Assert.Empty(cut.FindAll(".ap-slider"));
        Assert.Equal("true", cut.Find(".col-plum").GetAttribute("aria-checked"));
        Assert.Equal("full", Browser.Storage["ss-alarm-style"]);
        Assert.Equal("buttons", Browser.Storage["ss-alarm-answer"]);
        Assert.Equal("plum", Browser.Storage["ss-alarm-colour"]);
    }

    [Fact]
    public void Large_alarm_words_take_the_largest_size_that_fits()
    {
        // every letter half as wide as the size, so the numbers can be worked out by hand; lines 1 apart
        static BigLines Fit(string text, double width, double height) =>
            BigWords.Fit(BigWords.Of(text, BigTone.Task), width, height, max: 100, min: 20, s => s.Length * .5, ends: 1, pitch: 1);
        static string[] Lines(BigLines f) => f.Lines.Select(l => string.Join(' ', l.Select(w => w.Text))).ToArray();

        var read = Fit("Read", 180, 400); // 4 letters: 2 × size = 180
        Assert.Equal(["Read"], Lines(read));
        Assert.InRange(read.Size, 89, 90);

        var water = Fit("Drink water", 200, 400); // 5 letters a line: 2.5 × size = 200
        Assert.Equal(["Drink", "water"], Lines(water));
        Assert.InRange(water.Size, 79, 80);

        Assert.InRange(Fit("Drink water", 200, 100).Size, 49, 50); // a low box: two lines share the height

        // nothing fits even at the smallest: the word is cut into pieces, the rest ends in "…"
        var endless = Fit(new string('a', 100), 100, 40);
        Assert.Equal(20, endless.Size);
        Assert.Equal([new string('a', 10), new string('a', 9) + "…"], Lines(endless));
    }

    [Fact]
    public void The_sentence_style_reads_as_one_sentence()
    {
        static string Say(string name) => string.Join(' ', BigWords.Sentence(name, "9:30").SelectMany(r => r).Select(w => w.Text));

        Assert.Equal("It’s 9:30. You need to Read.", Say("Read"));
        Assert.Equal("It’s 9:30. You need to do Gym.", Say(" Gym "));
        Assert.Equal("It’s 9:30. You need to Go outside!", Say("Go outside!")); // its own ending stays
    }

    [Theory]
    [InlineData("Read", "You need to")]
    [InlineData("Drink water", "You need to")]
    [InlineData("Gym", "You need to do")]
    public void The_alarm_screen_leads_into_the_habits_name(string name, string lead) => Assert.Equal(lead, AlarmText.Lead(name));

    [Fact]
    public async Task The_alarm_screen_says_what_the_answer_did()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var day = new DateOnly(2026, 12, 25);
        var yes = AlarmText.Answered(read, will: true, streak: 21, day);
        var no = AlarmText.Answered(read, will: false, streak: 21, day);

        Assert.Equal("Read · 22 days in a row", yes.Line);
        Assert.Equal("Read is skipped for today", no.Line);
        Assert.NotEqual(yes.Words, no.Words);
        Assert.NotEqual(yes.Words, AlarmText.Answered(read, will: true, streak: 22, day.AddDays(1)).Words); // not the same every day
        Assert.Equal("Read · a good start", AlarmText.Answered(read, will: true, streak: 0, day).Line);
        Assert.Equal("One more for Drink water", AlarmText.Answered(read with { Name = "Drink water", Target = 8 }, true, 3, day).Line);
        Assert.Equal("This was a test, so nothing changed", AlarmText.Answered(AlarmText.SampleHabit, true, 0, day).Line);
        Assert.Equal(new AlarmReply("Back in 5 min", "Read · 9:35 PM"), AlarmText.Snoozed(read, 5, new DateTime(2026, 12, 25, 21, 30, 0)));
        Assert.Equal("Test reminder", AlarmText.NotificationTitle(AlarmText.TestHabit(alarm: true)));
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
    [InlineData("Read", "You need to Read")]
    [InlineData("Drink water", "You need to Drink water")]
    [InlineData("Gym", "You need to do Gym")]
    public void Title_reads_naturally(string name, string expected) => Assert.Equal(expected, AlarmText.Title(name));

    [Fact]
    public void When_says_how_long_until_the_habit()
    {
        Assert.Equal("in 5 min · 7:00 AM", AlarmText.When(new(7, 0), new DateTime(2026, 12, 3, 6, 55, 0)));
        Assert.Equal("7:00 AM", AlarmText.When(new(7, 0), new DateTime(2026, 12, 3, 7, 0, 0)));
        Assert.Equal("in 2 min · 12:42 PM", AlarmText.When(new(12, 42), new DateTime(2026, 12, 3, 12, 40, 0)));
        Assert.Equal("6:30 PM", AlarmText.Clock(new(18, 30)));
    }

    [Fact]
    public void Detail_joins_the_note_and_the_streak()
    {
        Assert.Equal("20 min · 12-day streak", AlarmText.Detail("20 min", 12));
        Assert.Equal("20 min", AlarmText.Detail("20 min", 0));
        Assert.Equal("", AlarmText.Detail(null, 0));
    }

    [Fact]
    public void The_notification_asks_and_offers_I_will_snooze_5_min_and_not_today()
    {
        var gym = new Habit("g", "Gym", "dumbbell", null, Habit.EveryDay, new(2026, 11, 1), Reminder: new(7, 0), RemindBefore: 15);

        Assert.Equal("Gym in 15 min", AlarmText.NotificationTitle(gym));
        Assert.Equal("Will you do it?", AlarmText.NotificationText(gym, 0));
        Assert.Equal("12-day streak", AlarmText.NotificationText(gym, 12));
        Assert.Equal(["I will", "Snooze 5 min", "Not today"], new[] { AlarmText.Will, AlarmText.SnoozeButton, AlarmText.NotToday });
        Assert.Equal([5, 10, 15], AlarmText.SnoozeMinutes);
    }
}

/// <summary>The phone's alarm screen draws the habit's icon from the same shapes the app shows.</summary>
public class IconShapesTests
{
    [Fact]
    public void Every_habit_icon_turns_into_path_data_shape_for_shape()
    {
        foreach (var name in Icon.HabitIcons)
        {
            var shapes = IconShapes.Of(name);
            var elements = Icon.Paths[name].Split('<').Length - 1;

            Assert.True(shapes.Count == elements, $"{name}: {shapes.Count} shapes for {elements} elements");
            Assert.All(shapes, d => Assert.StartsWith("M", d, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Circles_become_two_arcs_and_unknown_names_the_plain_circle()
    {
        Assert.Equal("M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0z", IconShapes.Of("no-such-icon").Single());
    }
}

/// <summary>"I will" on the phone's own alarm screen (or in the notification) checks the habit in when the app runs.</summary>
public class AlarmAnswersTests : AppTestContext
{
    public AlarmAnswersTests() : base(withSamples: false) { }

    [Fact]
    public async Task I_will_checks_the_habit_in_once_and_skips_deleted_or_done_ones()
    {
        var phone = new FakePhoneAlarms();
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(21, 0), alarm: true);
        var walk = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay, reminder: new(7, 0));
        await Store.TapAsync(walk.Id, Store.Today); // already done
        phone.MarkDone(read.Id, Store.Today);
        phone.MarkDone(walk.Id, Store.Today);
        phone.MarkDone("deleted-since", Store.Today);

        Assert.Equal(1, await AlarmAnswers.CheckInAsync(Store, phone));
        Assert.True(Store.IsDone(read.Id, Store.Today));
        Assert.True(Store.IsDone(walk.Id, Store.Today)); // not undone

        Assert.Equal(0, await AlarmAnswers.CheckInAsync(Store, phone)); // taken once
        Assert.True(Store.IsDone(read.Id, Store.Today));
    }

    [Fact]
    public async Task I_will_counts_one_more_for_a_counted_habit_and_never_a_future_day()
    {
        var phone = new FakePhoneAlarms();
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, target: 8, unit: "glasses", reminder: new(10, 0));
        phone.MarkDone(water.Id, Store.Today.AddDays(1)); // the phone's clock was ahead

        await AlarmAnswers.CheckInAsync(Store, phone);

        Assert.Equal(1, Store.CountOn(water.Id, Store.Today));
    }

    [Fact]
    public async Task Several_answers_come_as_one_note_one_sound_and_one_save()
    {
        var phone = new FakePhoneAlarms();
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(8, 0));
        var gym = await Store.AddAsync("Gym", "dumbbell", null, Habit.EveryDay, reminder: new(7, 0));
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, target: 8, unit: "glasses", reminder: new(9, 0));
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        phone.MarkDone(read.Id, Store.Today);
        phone.MarkDone(gym.Id, Store.Today);
        phone.MarkDone(water.Id, Store.Today);
        phone.MarkDone(water.Id, Store.Today);
        var notes = new List<string>();
        var saves = 0;
        Store.Noted += n => notes.Add(n.Text);
        Store.Changed += () => saves++;
        Browser.Sounds.Clear();

        Assert.Equal(4, await AlarmAnswers.CheckInAsync(Store, phone));

        Assert.Equal(["3 habits updated · Read, Gym and Water"], notes);
        Assert.Equal(["done"], Browser.Sounds);
        Assert.Equal(1, saves);
        Assert.True(Store.IsDone(read.Id, Store.Today));
        Assert.True(Store.IsDone(gym.Id, Store.Today));
        Assert.Equal(2, Store.CountOn(water.Id, Store.Today));
    }

    [Fact]
    public async Task One_answer_keeps_its_own_note_and_many_are_counted()
    {
        var phone = new FakePhoneAlarms();
        var ids = new List<string>();
        foreach (var name in new[] { "Read", "Gym", "Walk", "Write", "Sleep" })
            ids.Add((await Store.AddAsync(name, "book-open", null, Habit.EveryDay)).Id);

        phone.MarkDone(ids[4], Store.Today);
        await AlarmAnswers.CheckInAsync(Store, phone);
        Assert.Equal("Sleep · locked in", Store.TakeNote()!.Text);

        foreach (var id in ids.Take(4))
            phone.MarkDone(id, Store.Today);
        await AlarmAnswers.CheckInAsync(Store, phone);
        Assert.Equal("4 habits updated · Read, Gym and 2 more", Store.TakeNote()!.Text);
    }
}

public class EditHabitPhoneTests : AppTestContext
{
    private readonly FakePhoneAlarms phone = new();

    public EditHabitPhoneTests() : base(withSamples: false) => Services.AddSingleton<IPhoneAlarms>(phone);





    [Fact]
    public void Permissions_use_androids_names_and_each_row_opens_its_setting()
    {
        phone.NotificationsAllowed = false;
        phone.OverAppsAllowed = false;
        var cut = Render<PermissionsSettings>();

        Assert.Equal(["Required", "Alarm screen", "Test"], cut.FindAll(".gt").Select(e => e.TextContent));
        Assert.Contains("Notifications", cut.Find(".perm-notifications").TextContent);
        Assert.Equal("Allow", cut.Find(".perm-notifications .pill").TextContent);
        Assert.Contains("Allowed", cut.Find(".perm-fullscreen").TextContent);
        Assert.Contains("Display over other apps", cut.Find(".perm-overapps").TextContent);
        Assert.Contains("Unrestricted battery", cut.Find(".perm-battery").TextContent);
        Assert.Contains("Alarms and reminders", cut.Find(".perm-exactalarms").TextContent);
        Assert.Equal("3 of 5 allowed", cut.Find(".sum-title").TextContent);
        Assert.Equal("2 permissions required", cut.Find(".sum-text").TextContent);
        Assert.Equal("60 100", cut.Find(".sum-ring .part").GetAttribute("stroke-dasharray"));
        Assert.Empty(cut.FindAll(".sum-ring .tick"));
        Assert.DoesNotContain("Habit reminders", cut.Markup);

        // allowed in the phone's settings, then back to the app
        phone.NotificationsAllowed = true;
        phone.Change();
        cut.WaitForAssertion(() => Assert.Equal("4 of 5 allowed", cut.Find(".sum-title").TextContent));

        // allowed rows still open the phone's setting, to turn it off
        cut.Find(".perm-notifications").Click();
        cut.Find(".perm-fullscreen").Click();
        Assert.Equal([PhoneSetting.Notifications, PhoneSetting.FullScreen], phone.Opened);
    }

    [Fact]
    public void Settings_says_permissions_are_required_and_Give_access_opens_them()
    {
        phone.BatteryAllowed = false;
        phone.State = new(null, null, null, false); // exact alarms off too
        var cut = Render<Settings>();

        Assert.Contains("2 permissions required", cut.Find(".access-row").TextContent);
        Assert.Contains("Give access", cut.Find(".access-row").TextContent);
        Assert.Contains("2 required", cut.Find(".phone-permissions").TextContent);
        cut.Find(".access-row").Click();
        Assert.EndsWith("/settings/permissions", Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);

        phone.BatteryAllowed = true;
        phone.State = new(null, null, null, true);
        phone.Change();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".access-row")));
        Assert.Contains("All allowed", cut.Find(".phone-permissions").TextContent);
    }

    [Fact]
    public void Settings_opens_the_alarm_screen_page_and_its_preview_sends_a_test_alarm()
    {
        Render<Settings>().Find(".alarm-screen").Click();
        Assert.EndsWith("/settings/alarm", Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);

        var cut = Render<AlarmSettings>();
        Assert.Empty(cut.FindAll(".at"));
        cut.Find(".try").Click();
        Assert.Equal([true], phone.Tests);
        Assert.Contains("A test alarm comes at", cut.Find(".at").TextContent);
    }

    [Fact]
    public void Phones_with_auto_start_and_a_lock_screen_switch_list_them_and_how_to_lock_Enso()
    {
        var cut = Render<PermissionsSettings>();
        Assert.Empty(cut.FindAll(".perm-autostart"));
        Assert.Empty(cut.FindAll(".perm-lockscreen"));
        Assert.Empty(cut.FindAll(".perm-recents"));
        Assert.Equal("All allowed", cut.Find(".sum-title").TextContent); // the ring is full, with a tick
        Assert.NotNull(cut.Find(".sum-ring .tick"));

        phone.NeedsAutostart = true;
        phone.HasLockScreenSwitch = true;
        phone.LockScreenAllowed = false;
        phone.Change();
        cut.WaitForAssertion(() => Assert.Contains("Show on lock screen", cut.Find(".perm-lockscreen").TextContent));
        Assert.Equal("Allow", cut.Find(".perm-lockscreen .pill").TextContent);
        Assert.Contains("Review", cut.Find(".perm-autostart").TextContent); // Android doesn't tell apps
        Assert.Equal("5 of 6 allowed", cut.Find(".sum-title").TextContent);
        Assert.Contains("Background", cut.FindAll(".gt").Select(e => e.TextContent));

        cut.Find(".perm-recents").Click();
        Assert.Contains("tap the lock icon", cut.Find(".how-to").TextContent);
        cut.Find(".perm-autostart").Click();
        cut.Find(".perm-lockscreen").Click();
        Assert.Equal([PhoneSetting.Autostart, PhoneSetting.LockScreen], phone.Opened);
    }

    [Fact]
    public void The_technical_log_is_at_the_end_of_Reminder_logs_closed_until_tapped()
    {
        phone.State = new(null, null, null, true, ["6 Dec 14:12:00 went off: RING Read", "now: exact ok"]);

        Assert.DoesNotContain("went off", Render<Settings>().Markup); // not on the Settings tab

        var cut = Render<ReminderLogs>();
        Assert.Empty(cut.FindAll(".rl-lines li"));
        cut.Find(".rl-open").Click();
        Assert.Equal(["6 Dec 14:12:00 went off: RING Read", "now: exact ok"], cut.FindAll(".rl-lines li").Select(li => li.TextContent));
        Assert.Equal("true", cut.Find(".rl-open").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Permissions_show_the_next_reminder_a_problem_and_can_test()
    {
        phone.State = new("Read · today 6:55 PM", "Walk, shown · 6 Dec 12:42", "Saved reminders didn't have Cycle (6 Dec 12:45)", false);
        var cut = Render<PermissionsSettings>();

        Assert.Contains("Read · today 6:55 PM", cut.Find(".phone-next").TextContent);
        Assert.Contains("didn't have Cycle", cut.Find(".phone-problem").TextContent);
        Assert.Equal("Allow", cut.Find(".perm-exactalarms .pill").TextContent); // exact alarms are off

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

        Assert.Contains("Done today, so next: tomorrow, 7:00 PM.", cut.Find(".help").TextContent);
    }


}

public class ReminderHistoryTests : AppTestContext
{
    public ReminderHistoryTests() : base(withSamples: false) { }

    private static readonly DateTime Now = new(2026, 12, 3, 15, 30, 0);
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static Habit H(string id, string name) => new(id, name, "bell", null, Habit.EveryDay, DateOnly.MinValue);

    /// <summary>A day of reminders for the test device's sample habits (Gym, Run, Drink water).</summary>
    private static ReminderLog SampleDay()
    {
        var log = new ReminderLog();
        var gym = H("s-gym", "Gym");
        log.Rang(gym, Now.Date.AddHours(15).AddMinutes(19), Now.Date.AddHours(15).AddMinutes(19));
        log.Snoozed("s-gym", 5, Now.Date.AddHours(15).AddMinutes(19));
        log.Rang(gym, Now, Now.Date.AddHours(15).AddMinutes(24), again: true);
        log.Snoozed("s-gym", 5, Now.Date.AddHours(15).AddMinutes(24));
        log.Rang(gym, Now, Now.Date.AddHours(15).AddMinutes(29), again: true);
        log.Answered("s-gym", will: true, Now.Date.AddHours(15).AddMinutes(29));

        var run = H("s-run", "Run");
        log.Rang(run, Now.Date.AddHours(12).AddMinutes(42), Now.Date.AddHours(12).AddMinutes(42));
        log.Answered("s-run", will: false, Now.Date.AddHours(12).AddMinutes(43));

        log.Missed(H("s-water", "Water"), Now.Date.AddHours(8).AddMinutes(30), Now.Date.AddHours(9));
        return log;
    }

    [Fact]
    public void A_day_lists_each_reminder_newest_first_with_its_snoozes_and_answer()
    {
        var rows = ReminderRows.For(SampleDay(), new AlarmBook(), Now, Today, (_, _) => false);

        Assert.Equal(["Gym", "Run", "Water"], rows.Select(r => r.Name));
        Assert.Equal((true, 2, ReminderState.Will), (rows[0].Rang, rows[0].Snoozes, rows[0].State));
        Assert.Equal((true, 0, ReminderState.NotToday), (rows[1].Rang, rows[1].Snoozes, rows[1].State));
        Assert.Equal((false, ReminderState.Missed), (rows[2].Rang, rows[2].State));
    }

    [Fact]
    public async Task Today_also_lists_the_ones_still_to_come_and_a_check_in_counts_as_done()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(18, 55));
        var log = new ReminderLog();
        log.Rang(H("tea", "Tea"), Now.Date.AddHours(10), Now.Date.AddHours(10));
        log.Rang(H("run", "Run"), Now.Date.AddHours(11), Now.Date.AddHours(11));
        log.Snoozed("run", 10, Now.AddMinutes(-5)); // asks again at 15:35

        var rows = ReminderRows.For(log, AlarmBook.From(Store), Now, Today, (id, _) => id == "tea");

        Assert.Equal(["Read", "Run", "Tea"], rows.Select(r => r.Name));
        Assert.Equal(ReminderState.NotYet, rows[0].State);
        Assert.Equal(new DateTime(2026, 12, 3, 18, 55, 0), rows[0].At);
        Assert.Equal((ReminderState.Waiting, 1, (DateTime?)Now.AddMinutes(5)), (rows[1].State, rows[1].Snoozes, rows[1].Again));
        Assert.Equal(ReminderState.Done, rows[2].State);
        Assert.Equal(read.Id, rows[0].HabitId);
    }

    [Fact]
    public void Only_today_and_yesterday_are_kept()
    {
        var log = new ReminderLog();
        log.Rang(H("a", "Old"), Now.AddDays(-2), Now.AddDays(-2));
        log.Rang(H("b", "Yesterday"), Now.AddDays(-1), Now.AddDays(-1));
        log.Rang(H("c", "Today"), Now, Now);

        Assert.Equal(["Yesterday", "Today"], log.Entries.Select(e => e.Name));
        Assert.Equal(["Yesterday"], ReminderRows.For(log, new AlarmBook(), Now, Today.AddDays(-1), (_, _) => false).Select(r => r.Name));
    }

    [Fact]
    public void History_survives_saving_on_the_phone()
    {
        var json = JsonSerializer.Serialize(SampleDay(), AlarmBookJson.Default.ReminderLog);
        var back = JsonSerializer.Deserialize(json, AlarmBookJson.Default.ReminderLog)!;

        Assert.Equal(2, ReminderRows.For(back, new AlarmBook(), Now, Today, (_, _) => false)[0].Snoozes);
    }

    [Fact]
    public void The_list_shows_a_bell_one_snooze_mark_each_and_the_answer_and_switches_to_yesterday()
    {
        var log = SampleDay();
        log.Rang(H("journal", "Journal"), Now.Date.AddDays(-1).AddHours(22), Now.Date.AddDays(-1).AddHours(22));
        var cut = Render<ReminderHistory>(p => p.Add(x => x.Log, log).Add(x => x.Book, new AlarmBook()).Add(x => x.Now, Now));

        var gym = cut.FindAll(".rh-row")[0];
        Assert.Single(gym.QuerySelectorAll(".mk.ring"));
        Assert.Equal(2, gym.QuerySelectorAll(".mk.z").Length);
        Assert.Single(gym.QuerySelectorAll(".mk.yes"));
        Assert.Equal("Rang, snoozed 2 times, I will", gym.QuerySelector(".rh-marks")!.GetAttribute("aria-label"));
        Assert.Single(cut.FindAll(".rh-row")[1].QuerySelectorAll(".mk.no"));
        Assert.Contains("Didn't ring", cut.FindAll(".rh-row")[2].TextContent);

        cut.FindAll(".rh-days button").Single(b => b.TextContent == "Yesterday").Click();
        Assert.Equal(["Journal"], cut.FindAll(".rh-habit").Select(e => e.TextContent));
    }

    [Fact]
    public async Task Settings_has_one_Reminder_logs_row_with_todays_count_and_no_list()
    {
        await Store.LoadSampleAsync(); // the habits the sample day is about
        Services.AddSingleton<IPhoneAlarms>(new FakePhoneAlarms { Log = SampleDay() });
        Clock.SetUtcNow(new DateTimeOffset(Now, TimeSpan.Zero));

        var cut = Render<Settings>();

        Assert.Empty(cut.FindAll(".rh-row"));
        Assert.Contains("3 today", cut.Find(".phone-logs").TextContent);
        cut.Find(".phone-logs").Click();
        Assert.EndsWith("/reminder-logs", Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri);
    }

    [Fact]
    public async Task Reminder_logs_lists_todays_reminders()
    {
        await Store.LoadSampleAsync(); // the habits the sample day is about
        Services.AddSingleton<IPhoneAlarms>(new FakePhoneAlarms { Log = SampleDay() });
        Clock.SetUtcNow(new DateTimeOffset(Now, TimeSpan.Zero));

        var cut = Render<ReminderLogs>();

        Assert.Equal("Reminder logs", cut.Find("h1").TextContent);
        Assert.Equal(["Gym", "Run", "Water"], cut.FindAll(".rh-habit").Select(e => e.TextContent));
    }

    [Fact]
    public async Task Reminder_logs_leave_out_habits_that_are_no_longer_on_this_device()
    {
        await Store.LoadSampleAsync(); // the habits the sample day is about
        var log = SampleDay();
        log.Rang(H("old-account", "Yoga"), Now.Date.AddHours(7), Now.Date.AddHours(7)); // signed out since
        log.Rang(AlarmText.TestHabit(alarm: true), Now.Date.AddHours(14), Now.Date.AddHours(14));
        Services.AddSingleton<IPhoneAlarms>(new FakePhoneAlarms { Log = log });
        Clock.SetUtcNow(new DateTimeOffset(Now, TimeSpan.Zero));

        Assert.Equal(["Gym", "Test reminder", "Run", "Water"],
            Render<ReminderLogs>().FindAll(".rh-habit").Select(e => e.TextContent));
        Assert.Contains("4 today", Render<Settings>().Find(".phone-logs").TextContent);
    }

    [Fact]
    public async Task Sign_out_Erase_all_data_and_sample_habits_wipe_what_the_phone_recorded()
    {
        var events = new List<string>();
        Store.Wiped += () => events.Add("wiped");
        Store.Changed += () => events.Add("changed");

        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(21, 0));
        Assert.DoesNotContain("wiped", events); // an ordinary change keeps the logs

        foreach (var wipe in new Func<Task>[] { Sync.SignOutAsync, Store.ClearAllAsync, Store.LoadSampleAsync })
        {
            events.Clear();
            await wipe();
            Assert.Equal("wiped", events.FirstOrDefault()); // before the alarms are set again from what's left
        }
    }
}
