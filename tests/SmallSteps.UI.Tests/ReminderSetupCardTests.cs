using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>Today → "Finish reminder setup": the permissions reminders need, as a checklist, until all are done.</summary>
public class ReminderSetupCardTests : AppTestContext
{
    private FakePhoneAlarms OnPhone(FakePhoneAlarms phone)
    {
        Services.AddSingleton<IPhoneAlarms>(phone);
        return phone;
    }

    private Task<Habit> ReadAt9Async() =>
        Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(21, 0), alarm: true);

    [Fact]
    public async Task The_web_app_has_no_setup_card()
    {
        await ReadAt9Async();

        Assert.Empty(Render<Today>().FindAll(".rs"));
    }

    [Fact]
    public async Task No_card_without_a_reminder_or_when_everything_is_allowed()
    {
        var phone = OnPhone(new FakePhoneAlarms { BatteryAllowed = false });

        var cut = Render<Today>();
        Assert.Empty(cut.FindAll(".rs")); // nothing to set up while no habit has a reminder

        phone.BatteryAllowed = true;
        await ReadAt9Async();
        cut.Render();
        Assert.Empty(cut.FindAll(".rs")); // a reminder, but the phone already allows everything
    }

    [Fact]
    public async Task The_card_counts_the_steps_and_opens_into_a_checklist()
    {
        var phone = OnPhone(new FakePhoneAlarms { BatteryAllowed = false, OverAppsAllowed = false });
        await ReadAt9Async();
        var cut = Render<Today>();

        Assert.Equal("Finish reminder setup", cut.Find(".rs-title").TextContent);
        Assert.Equal("3/5", cut.Find(".ring-num").TextContent);
        Assert.Equal("2 steps left so Read rings on time", cut.Find(".rs-sub").TextContent);
        Assert.Empty(cut.FindAll(".rs-step")); // closed until tapped

        cut.Find(".rs-toggle").Click();
        Assert.Equal("true", cut.Find(".rs-toggle").GetAttribute("aria-expanded"));
        Assert.Equal(5, cut.FindAll(".rs-step").Count);
        Assert.Equal(["Notifications", "Alarms and reminders", "Full-screen notifications"],
            cut.FindAll(".rs-step.ok .rs-name").Select(e => e.TextContent));
        Assert.Equal(["Allow", "Allow"], cut.FindAll(".rs-pill").Select(e => e.TextContent));

        cut.FindAll("button.rs-step").Single(b => b.TextContent.Contains("Unrestricted battery")).Click();
        Assert.Equal([PhoneSetting.Battery], phone.Opened);

        // allowed on the phone's page, then back in Ensō
        phone.BatteryAllowed = true;
        phone.Change();
        cut.WaitForAssertion(() => Assert.Equal("4/5", cut.Find(".ring-num").TextContent));
        Assert.Equal("1 step left so Read rings on time", cut.Find(".rs-sub").TextContent);
    }

    [Fact]
    public async Task Auto_start_counts_once_opened_and_the_card_says_ready_then_closes()
    {
        var phone = OnPhone(new FakePhoneAlarms { NeedsAutostart = true });
        await ReadAt9Async();
        var cut = Render<Today>();

        Assert.Equal("5/6", cut.Find(".ring-num").TextContent);
        cut.Find(".rs-toggle").Click();
        var autostart = cut.Find("button.rs-step");
        Assert.Contains("Auto-start", autostart.TextContent);
        Assert.Equal("Open", cut.Find(".rs-pill").TextContent); // Android doesn't say whether it's on

        autostart.Click();

        Assert.Equal([PhoneSetting.Autostart], phone.Opened);
        cut.WaitForAssertion(() => Assert.Equal("Reminders are ready", cut.Find(".rs-title").TextContent));
        Assert.Equal("All permissions are allowed.", cut.Find(".rs-sub").TextContent);
        Assert.Empty(cut.FindAll(".rs-step"));

        cut.Find(".rs-close").Click();
        Assert.Empty(cut.FindAll(".rs"));
    }

    [Fact]
    public async Task Several_reminders_and_notifications_refused_before()
    {
        var phone = OnPhone(new FakePhoneAlarms { NotificationsAllowed = false });
        await ReadAt9Async();
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay, reminder: new(7, 0));
        var cut = Render<Today>();

        Assert.Equal("1 step left so your reminders ring on time", cut.Find(".rs-sub").TextContent);
        cut.Find(".rs-toggle").Click();
        cut.Find("button.rs-step").Click();

        // Android's question first; refused before, so only the phone's settings can allow it now
        Assert.Equal(1, phone.Asked);
        Assert.Equal([PhoneSetting.Notifications], phone.Opened);
    }
}
