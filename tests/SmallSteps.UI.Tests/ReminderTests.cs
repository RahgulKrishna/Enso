using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class ReminderTimeTests : AppTestContext
{
    public ReminderTimeTests() : base(withSamples: false) { }

    [Fact]
    public async Task Reminder_time_is_saved_and_read_back()
    {
        var habit = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses", new TimeOnly(10, 30));

        Assert.Contains("\"reminder\":\"10:30\"", Store.ExportJson());

        var copy = HabitStore.Parse(Store.ExportJson())!;
        Assert.Equal(new TimeOnly(10, 30), copy.Habits.Single().ToHabit().Reminder);
        Assert.Equal(new TimeOnly(10, 30), Store.Get(habit.Id)!.Reminder);
    }

    [Fact]
    public async Task No_reminder_by_default()
    {
        var habit = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);

        Assert.Null(Store.Get(habit.Id)!.Reminder);
    }

    [Fact]
    public void Edit_screen_saves_a_reminder()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Stretch");

        cut.Find(".remind-toggle input").Change(true);
        cut.Find("input.time").Change("07:45");
        cut.Find("form").Submit();

        Assert.Equal(new TimeOnly(7, 45), Store.Active.Single().Reminder);
    }

    [Fact]
    public void Edit_screen_explains_reminders_need_turning_on()
    {
        var cut = Render<EditHabit>();

        cut.Find(".remind-toggle input").Change(true);

        Assert.Contains("Turn on reminders in Settings", cut.Markup);
    }
}

public class RemindersSettingTests : AppTestContext
{
    [Fact]
    public void Signed_out_explains_sign_in_is_needed()
    {
        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        Assert.Contains("Sign in with Google to get reminders", cut.Markup);
        Assert.True(cut.Find(".toggle-row.off .switch").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Turning_on_registers_this_device()
    {
        await Sync.SignInAsync();
        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        cut.Find("input.switch[type=checkbox]").Change(true);

        cut.WaitForAssertion(() => Assert.Equal(ReminderStatus.On, Reminders.Status));
        Assert.Contains("uid-1", Cloud.ReminderDevices);
        Assert.Contains("only get it if the habit isn't done", cut.Markup);
    }

    [Fact]
    public async Task Blocked_notifications_say_how_to_fix_it()
    {
        await Sync.SignInAsync();
        Cloud.ReminderAnswer = "denied";
        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        cut.Find("input.switch[type=checkbox]").Change(true);

        cut.WaitForAssertion(() => Assert.Contains("Notifications are blocked", cut.Markup));
    }

    [Fact]
    public async Task Test_notification_can_be_sent_when_reminders_are_on()
    {
        await Sync.SignInAsync();
        await Reminders.TurnOnAsync();
        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        cut.Find("button.test-notify").Click();

        cut.WaitForAssertion(() => Assert.Contains("Sent. If you don't see it", cut.Markup));
        Assert.Equal(1, Cloud.TestNotifications);
    }

    [Fact]
    public async Task Settings_shows_when_the_last_reminder_arrived()
    {
        await Sync.SignInAsync();
        await Reminders.TurnOnAsync();
        Cloud.LastReminderMs = new DateTimeOffset(DateTime.Today.AddHours(19).AddMinutes(30)).ToUnixTimeMilliseconds();

        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        cut.WaitForAssertion(() => Assert.Contains("today, 7:30 PM", cut.Find(".last-reminder").TextContent));
    }

    [Fact]
    public async Task Settings_says_no_reminder_has_arrived_yet()
    {
        await Sync.SignInAsync();
        await Reminders.TurnOnAsync();

        var cut = Render<PermissionsSettings>(); // the web app's Settings → Notifications

        cut.WaitForAssertion(() => Assert.Contains("none yet", cut.Find(".last-reminder").TextContent));
    }

    [Fact]
    public async Task Turning_off_forgets_this_device()
    {
        await Sync.SignInAsync();
        await Reminders.TurnOnAsync();

        await Reminders.TurnOffAsync();

        Assert.Equal(ReminderStatus.Off, Reminders.Status);
        Assert.Empty(Cloud.ReminderDevices);
    }

    [Theory]
    [InlineData("install", ReminderStatus.NeedsInstall)]
    [InlineData("not-configured", ReminderStatus.NotConfigured)]
    [InlineData("weird", ReminderStatus.Failed)]
    public void Status_from_the_browser_is_understood(string raw, ReminderStatus expected) =>
        Assert.Equal(expected, Reminders.Parse(raw));
}

public class ReminderTimeInputTests : AppTestContext
{
    public ReminderTimeInputTests() : base(withSamples: false) { }

    [Theory]
    [InlineData("19:19")]
    [InlineData("19:19:00")]
    public void Phone_time_formats_are_saved(string value)
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Workout");
        cut.Find(".remind-toggle input").Change(true);

        cut.Find("input.time").Input(value);   // phones send "input" while the picker moves
        cut.Find("form").Submit();

        Assert.Equal(new TimeOnly(19, 19), Store.Active.Single().Reminder);
    }

    [Fact]
    public async Task Changing_the_time_of_an_existing_habit_is_saved()
    {
        var habit = await Store.AddAsync("Workout", "dumbbell", null, Habit.EveryDay, reminder: new TimeOnly(9, 0));
        var cut = Render<EditHabit>(p => p.Add(x => x.Id, habit.Id));

        Assert.Equal("09:00", cut.Find("input.time").GetAttribute("value"));
        cut.Find("input.time").Change("19:19");
        cut.Find("form").Submit();

        Assert.Equal(new TimeOnly(19, 19), Store.Get(habit.Id)!.Reminder);
    }
}
