using System.Globalization;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>What the full test of 1 Jan 2027 found, one test for each thing that was wrong.</summary>
public class SavedDateTests : AppTestContext
{
    public SavedDateTests() : base(withSamples: false) { }

    [Theory]
    [InlineData("th-TH")] // writes 2569 for 2026
    [InlineData("fa-IR")] // 1405
    [InlineData("ar-SA")] // 1448
    public async Task Dates_are_saved_the_same_on_every_phone(string phone)
    {
        var was = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(phone);
        try
        {
            var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
            await Store.TapAsync(read.Id, Store.Today);
            await Store.DownloadBackupAsync();

            Assert.Contains("\"createdOn\":\"2026-12-03\"", Store.ExportJson());
            Assert.Contains("\"2026-12-03\":{", Store.ExportJson());
            Assert.Equal("enso-backup-2026-12-03.json", Browser.LastDownload!.Value.Name);

            var again = new HabitStore(Clock, Browser);
            await again.EnsureLoadedAsync();
            Assert.True(again.IsDone(read.Id, again.Today));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Theory]
    [InlineData("2569-12-03")] // Thai
    [InlineData("1405-09-12")] // Persian
    public async Task Days_an_older_version_saved_in_the_phones_own_calendar_come_back(string saved)
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Store.Today);
        var old = Store.ExportJson().Replace("2026-12-03", saved, StringComparison.Ordinal);

        Assert.True(await Store.RestoreAsync(old));

        Assert.Equal(new DateOnly(2026, 12, 3), Store.Get(read.Id)!.CreatedOn);
        Assert.True(Store.IsDone(read.Id, Store.Today));
    }
}

public class SmallMishapTests : AppTestContext
{
    public SmallMishapTests() : base(withSamples: false) { }

    [Fact]
    public async Task Cancelling_a_rest_day_brings_the_glasses_back()
    {
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses");
        await Store.SetCountAsync(water.Id, Store.Today, 5);

        await Store.SetRestAsync(water.Id, Store.Today, true);
        Assert.Equal(0, Store.CountOn(water.Id, Store.Today));
        await Store.SetRestAsync(water.Id, Store.Today, false);

        Assert.Equal(5, Store.CountOn(water.Id, Store.Today));
    }

    [Fact]
    public async Task Glasses_counted_since_the_rest_day_are_not_replaced()
    {
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses");
        await Store.SetCountAsync(water.Id, Store.Today, 5);
        await Store.SetRestAsync(water.Id, Store.Today, true);
        await Store.TapAsync(water.Id, Store.Today); // drank one after all: no rest day any more

        await Store.SetRestAsync(water.Id, Store.Today, false);

        Assert.Equal(1, Store.CountOn(water.Id, Store.Today));
    }

    [Fact]
    public void A_double_tap_on_Add_habit_adds_it_once()
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input("Cricket");
        cut.Find("form").Submit();
        while (cut.FindAll(".next-step").Count > 0)
            cut.Find(".next-step").Click();

        cut.Find(".add-btn").Click();
        cut.Find(".add-btn").Click();

        Assert.Single(Store.Active);
    }

    [Fact]
    public async Task An_archived_habit_does_not_ask_for_a_tap_on_its_days()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        Assert.Contains("Tap a day to change it", Render<HabitDetail>(p => p.Add(d => d.Id, read.Id)).Markup);

        await Store.SetArchivedAsync(read.Id, true);

        Assert.DoesNotContain("Tap a day to change it", Render<HabitDetail>(p => p.Add(d => d.Id, read.Id)).Markup);
    }

    [Fact]
    public async Task Check_for_updates_without_a_connection_does_not_say_up_to_date()
    {
        Services.AddSingleton<IAppAbout>(new FakeAppAbout { Offline = true });
        var cut = Render<AboutSettings>();

        await cut.Find(".check-update").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Equal("Couldn't check", cut.Find(".check-update .val").TextContent));
    }

    [Fact]
    public async Task You_says_why_signing_in_did_not_work()
    {
        Cloud.Online = false;
        var cut = Render<Settings>();

        await cut.Find("button.google").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.StartsWith("Can't reach Google", cut.Find(".sign-err").TextContent));
    }

    [Fact]
    public async Task The_phone_says_where_the_backup_went()
    {
        Browser.SavedTo = "Downloads";

        await Store.DownloadBackupAsync();
        Assert.Equal("Backup saved to Downloads", Store.TakeNote()!.Text);

        Browser.DiskFull = true;
        await Store.DownloadCsvAsync();
        Assert.StartsWith("CSV file couldn't be saved", Store.TakeNote()!.Text);

        Browser.DiskFull = false;
        Browser.SavedTo = null; // a website: the browser shows its own download
        await Store.DownloadBackupAsync();
        Assert.Null(Store.TakeNote());
    }

    [Fact]
    public async Task The_same_backup_can_be_chosen_again_after_Cancel()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var backup = InputFileContent.CreateFromText(Store.ExportJson(), "backup.json");
        var cut = Render<DataSettings>();
        var first = cut.FindComponent<InputFile>().Instance;

        cut.FindComponent<InputFile>().UploadFiles(backup);
        cut.WaitForAssertion(() => Assert.Contains("Cancel", cut.Markup));

        // a browser says nothing when the file is the one the box holds already, so the box is a new one
        cut.WaitForAssertion(() => Assert.NotSame(first, cut.FindComponent<InputFile>().Instance));
    }
}

/// <summary>Ensō open twice in one browser, not signed in.</summary>
public class TwoTabsTests : AppTestContext
{
    public TwoTabsTests() : base(withSamples: false) { }

    [Fact]
    public async Task What_the_other_tab_saved_is_taken_over()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var other = new HabitStore(Clock, Browser);
        await other.EnsureLoadedAsync();
        Clock.Advance(TimeSpan.FromMinutes(1));
        await other.TapAsync(read.Id, other.Today);
        var (woke, changed) = (0, 0);
        Store.Woke += () => woke++;
        Store.Changed += () => changed++;

        await Store.TakeSavedAsync(other.ExportJson());

        Assert.True(Store.IsDone(read.Id, Store.Today));
        Assert.Equal((1, 0), (woke, changed)); // drawn again, not uploaded a second time
    }

    [Fact]
    public async Task Older_data_or_another_account_is_left_alone()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var old = Store.ExportJson();
        Clock.Advance(TimeSpan.FromMinutes(1));
        await Store.TapAsync(read.Id, Store.Today);

        await Store.TakeSavedAsync(old);
        Assert.True(Store.IsDone(read.Id, Store.Today));

        var other = HabitStore.Parse(old)!;
        other.LinkedUid = "uid-9";
        other.UpdatedAt = long.MaxValue;
        await Store.TakeSavedAsync(JsonSerializer.Serialize(other, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.True(Store.IsDone(read.Id, Store.Today));
    }
}

/// <summary>An account whose data this version can't read.</summary>
public class UnreadableAccountTests : AppTestContext
{
    public UnreadableAccountTests() : base(withSamples: false) { }

    [Fact]
    public async Task A_new_device_never_saves_over_it()
    {
        Cloud.Docs["uid-1"] = "{\"version\":9,\"habits\":\"something newer\"}";

        await Sync.SignInAsync();
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);

        Assert.Equal("{\"version\":9,\"habits\":\"something newer\"}", Cloud.Docs["uid-1"]);
        Assert.Contains("couldn't be read", Sync.Error);
    }

    [Fact]
    public async Task A_device_that_has_the_habits_repairs_it()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Sync.SignInAsync();

        await Cloud.PushFromOtherDeviceAsync("uid-1", "damaged");
        await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);

        Assert.Equal(["Read", "Walk"], HabitStore.Parse(Cloud.Docs["uid-1"])!.Habits.Select(h => h.Name));
    }
}

/// <summary>What the phone says and shows while the app is closed.</summary>
public class ClosedAppTests : AppTestContext
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    public ClosedAppTests() : base(withSamples: false) { }

    private async Task<AlarmBook> ReadForFiveDaysAsync()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay, reminder: new(21, 0), alarm: true);
        var data = HabitStore.Parse(Store.ExportJson())!;
        data.Habits[0].CreatedOn = "2026-11-01";
        await Store.ReplaceAsync(data);
        for (var d = 1; d <= 5; d++)
            await Store.SetCountAsync(read.Id, Today.AddDays(-d), 1);
        return AlarmBook.From(Store);
    }

    [Fact]
    public async Task The_streak_in_a_reminder_goes_on_with_the_answers()
    {
        var book = await ReadForFiveDaysAsync();
        var id = book.Habits[0].Id;
        Assert.Equal(5, book.StreakOn(id, Today));

        book.Answered(id, Today, will: true);

        Assert.Equal(6, book.StreakOn(id, Today));
        Assert.Equal(6, book.StreakOn(id, Today.AddDays(1)));
        Assert.Equal(0, book.StreakOn(id, Today.AddDays(2))); // the day between was missed
    }

    [Fact]
    public async Task A_rest_day_ends_the_reminders_of_that_day()
    {
        var book = await ReadForFiveDaysAsync();
        var id = book.Habits[0].Id;
        Assert.False(book.IsOver(id, Today));

        await Store.SetRestAsync(id, Today, true);
        book = AlarmBook.From(Store);

        Assert.True(book.IsOver(id, Today));
        Assert.Equal(new DateTime(2026, 12, 4, 21, 0, 0), book.Next(id, new DateTime(2026, 12, 3, 12, 0, 0)));
    }

    [Fact]
    public async Task Answers_that_still_wait_count_on_the_widget()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var water = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses");
        await Store.TapAsync(water.Id, Today);
        var book = WidgetBook.From(Store);

        book.TakeIn([new(read.Id, Today), new(water.Id, Today), new(water.Id, Today.AddDays(-1)), new("gone", Today)], Today);

        Assert.True(book.IsDone(read.Id));
        Assert.Equal("2 of 8 glasses", book.On(Today).Single(r => r.Name == "Water").Hint);
    }
}
