using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class StoredDataMergeTests
{
    private static StoredHabit H(string id, int order) => new() { Id = id, Name = id, Icon = "check", Days = [.. Habit.EveryDay], CreatedOn = "2026-11-01", Order = order };

    [Fact]
    public void Keeps_habits_from_both_and_the_higher_count_per_day()
    {
        var local = new StoredData { Name = "Local", Habits = [H("a", 0), H("b", 1)], Counts = new() { ["2026-12-01"] = new() { ["a"] = 3, ["b"] = 1 } }, UpdatedAt = 5 };
        var remote = new StoredData { Name = "Remote", Habits = [H("a", 0), H("c", 1)], Counts = new() { ["2026-12-01"] = new() { ["a"] = 5 }, ["2026-12-02"] = new() { ["c"] = 1 } }, UpdatedAt = 9 };

        var merged = StoredDataMerge.Merge(local, remote);

        Assert.Equal(["a", "c", "b"], merged.Habits.OrderBy(h => h.Order).Select(h => h.Id));
        Assert.Equal(5, merged.Counts["2026-12-01"]["a"]);
        Assert.Equal(1, merged.Counts["2026-12-01"]["b"]);
        Assert.Equal(1, merged.Counts["2026-12-02"]["c"]);
        Assert.Equal("Remote", merged.Name);
        Assert.Equal(9, merged.UpdatedAt);
    }
}

public class BackupTests : AppTestContext
{
    [Fact]
    public async Task Backup_round_trips()
    {
        var json = Store.ExportJson();
        var habits = Store.Active.Select(h => h.Id).ToList();
        await Store.ClearAllAsync();

        Assert.True(await Store.RestoreAsync(json));

        Assert.Equal(habits, Store.Active.Select(h => h.Id));
    }

    [Fact]
    public async Task A_repeating_reminder_is_saved_and_read_back()
    {
        var added = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 8, "glasses", new TimeOnly(9, 0),
            repeat: new ReminderRepeat(2, new TimeOnly(21, 0)));
        Assert.Contains("\"repeatHours\":2", Store.ExportJson());
        Assert.Contains("\"repeatUntil\":\"21:00\"", Store.ExportJson());

        var json = Store.ExportJson();
        await Store.ClearAllAsync();
        Assert.True(await Store.RestoreAsync(json));

        Assert.Equal(new ReminderRepeat(2, new TimeOnly(21, 0)), Store.Get(added.Id)!.Repeat);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"foo\":1}")]
    [InlineData("")]
    public async Task Other_files_are_refused_and_change_nothing(string text)
    {
        var count = Store.Active.Count;

        Assert.False(await Store.RestoreAsync(text));

        Assert.Equal(count, Store.Active.Count);
    }

    [Fact]
    public async Task Download_backup_is_json()
    {
        await Store.DownloadBackupAsync();

        Assert.Equal("enso-backup-2026-12-03.json", Browser.LastDownload?.Name);
        Assert.NotNull(HabitStore.Parse(Browser.LastDownload?.Text));
    }
}

public class CloudSyncTests : AppTestContext
{
    [Fact]
    public async Task Where_sign_in_cant_work_the_app_says_so_and_stays_on_the_device()
    {
        Cloud.CanSignIn = false; // the Android app, until native Google sign-in

        await Sync.SignInAsync();

        Assert.Null(Sync.User);
        Assert.False(Sync.Available);
        Assert.Contains("next update", Sync.Error);
    }

    public CloudSyncTests() : base(withSamples: false) { }

    private static string AccountWith(params string[] names)
    {
        var data = new StoredData
        {
            Onboarded = true,
            UpdatedAt = 1,
            Habits = names.Select((n, i) => new StoredHabit { Id = "r" + i, Name = n, Icon = "check", Days = [.. Habit.EveryDay], CreatedOn = "2026-11-01", Order = i }).ToList(),
        };
        return System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    }

    [Fact]
    public async Task New_account_gets_this_devices_habits()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);

        await Sync.SignInAsync();

        Assert.Equal(SyncState.Synced, Sync.State);
        Assert.Contains("Read", Cloud.Docs["uid-1"]);
        Assert.Equal("uid-1", Store.LinkedUid);
    }

    [Fact]
    public async Task New_device_gets_the_accounts_habits_and_google_first_name()
    {
        Cloud.Docs["uid-1"] = AccountWith("Walk", "Water");

        await Sync.SignInAsync();

        Assert.Equal(["Walk", "Water"], Store.Active.Select(h => h.Name));
        Assert.True(Store.Onboarded);
        Assert.Equal("Rahgul", Store.Name);
    }

    [Fact]
    public async Task Habits_on_both_are_merged_not_lost()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        Cloud.Docs["uid-1"] = AccountWith("Walk");

        await Sync.SignInAsync();

        Assert.Equal(["Walk", "Read"], Store.Active.Select(h => h.Name));
        Assert.Contains("Read", Cloud.Docs["uid-1"]);
        Assert.Contains("Walk", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Changes_upload_after_sign_in()
    {
        await Sync.SignInAsync();
        var saves = Cloud.Saves.Count;

        await Store.AddAsync("Stretch", "activity", null, Habit.EveryDay);
        await Task.Yield();

        Assert.True(Cloud.Saves.Count > saves);
        Assert.Contains("Stretch", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Newer_data_from_another_device_is_applied()
    {
        await Sync.SignInAsync();
        var newer = HabitStore.Parse(AccountWith("Meditate"))!;
        newer.UpdatedAt = Store.UpdatedAt + 1000;

        await Cloud.PushFromOtherDeviceAsync("uid-1", Serialize(newer));

        Assert.Equal(["Meditate"], Store.Active.Select(h => h.Name));
    }

    [Fact]
    public async Task Older_data_from_another_device_is_ignored()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Sync.SignInAsync();

        await Cloud.PushFromOtherDeviceAsync("uid-1", AccountWith("Old")); // UpdatedAt = 1

        Assert.Equal(["Read"], Store.Active.Select(h => h.Name));
    }

    [Fact]
    public async Task Sign_out_clears_the_device_but_not_the_account()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Sync.SignInAsync();

        await Sync.SignOutAsync();

        Assert.Empty(Store.Active);
        Assert.False(Store.Onboarded);
        Assert.Equal(SyncState.SignedOut, Sync.State);
        Assert.Contains("Read", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Offline_sign_in_shows_a_friendly_error()
    {
        Cloud.Online = false;

        await Sync.SignInAsync();

        Assert.Null(Sync.User);
        Assert.StartsWith("Can't reach Google", Sync.Error);
    }

    [Fact]
    public async Task Unauthorized_domain_explains_the_fix()
    {
        Cloud.SignInResult = "auth/unauthorized-domain";

        await Sync.SignInAsync();

        Assert.Contains("Authorized domains", Sync.Error);
        Assert.Equal(SyncState.SignedOut, Sync.State);
    }

    [Fact]
    public void Welcome_continue_with_google_goes_to_today()
    {
        Cloud.Docs["uid-1"] = AccountWith("Walk");
        var cut = Render<Welcome>();

        cut.Find("button.google").Click();

        cut.WaitForAssertion(() => Assert.EndsWith("/", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Equal(["Walk"], Store.Active.Select(h => h.Name));
    }

    [Fact]
    public void Welcome_can_skip_the_account()
    {
        var cut = Render<Welcome>();

        cut.FindAll("button").Single(b => b.TextContent == "Use without an account").Click();

        Assert.NotNull(cut.Find(".name-field input"));
    }

    [Fact]
    public void Back_on_the_name_step_shows_the_sign_in_choice_again()
    {
        var cut = Render<Welcome>();
        cut.FindAll("button").Single(b => b.TextContent == "Use without an account").Click();
        cut.Find(".name-field input").Input("Ar");

        cut.Find(".w-back").Click();

        Assert.Empty(cut.FindAll(".name-field"));
        Assert.NotNull(cut.Find("button.google"));
        cut.FindAll("button").Single(b => b.TextContent == "Use without an account").Click();
        Assert.Equal("", cut.Find(".name-field input").GetAttribute("value") ?? "");
    }

    [Fact]
    public void Get_started_needs_a_name()
    {
        var cut = Render<Welcome>();
        cut.FindAll("button").Single(b => b.TextContent == "Use without an account").Click();

        cut.FindAll("button").Single(b => b.TextContent == "Get started").Click();

        Assert.Equal("Enter your name to get started", cut.Find(".name-err").TextContent);
        Assert.False(Store.Onboarded);

        cut.Find(".name-field input").Input("Arun");
        cut.FindAll("button").Single(b => b.TextContent == "Get started").Click();
        cut.WaitForAssertion(() => Assert.True(Store.Onboarded));
        Assert.Equal("Arun", Store.Name);
    }

    private static string Serialize(StoredData d) =>
        System.Text.Json.JsonSerializer.Serialize(d, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
}

public class SettingsAccountTests : AppTestContext
{
    [Fact]
    public void Signed_out_shows_sign_in()
    {
        Assert.Contains("Sign in with Google", Render<AccountSettings>().Markup);
        Assert.Contains("Not signed in", Render<Settings>().Find(".profile").TextContent);
        Assert.Contains("Your habits are stored only in this browser.", Render<AboutSettings>().Markup);
    }

    [Fact]
    public async Task Signed_in_shows_email_status_and_sign_out()
    {
        await Sync.SignInAsync();
        var cut = Render<AccountSettings>();

        Assert.Contains("r@example.com", cut.Markup);
        Assert.Contains("Synced to your Google account", cut.Markup);
        cut.FindAll("button.it").Single(b => b.TextContent.Contains("Sign out")).Click();
        Assert.Contains("stay safe in your Google account", cut.Find(".confirm p").TextContent);
    }
}

/// <summary>The third tab is you: your Google photo in the tab bar, and your profile on top of Settings.</summary>
public class YouTabTests : AppTestContext
{
    [Fact]
    public void Signed_out_the_tab_is_a_person_and_Settings_offers_Google()
    {
        var tab = Render<TabBar>().FindAll(".tab")[2];
        Assert.Equal("You", tab.TextContent.Trim());
        Assert.Empty(tab.QuerySelectorAll("img"));
        Assert.NotNull(tab.QuerySelector(".me svg"));

        var cut = Render<Settings>();
        Assert.Contains("Not signed in", cut.Find(".pmail").TextContent);
        Assert.Equal("Sign in with Google", cut.Find(".google").TextContent.Trim());

        cut.Find(".google").Click();

        Assert.NotNull(Sync.User);
        Assert.Contains("r@example.com", cut.Find(".pmail").TextContent);
        Assert.Empty(cut.FindAll(".google"));
    }

    [Fact]
    public async Task The_tab_shows_initials_from_the_name()
    {
        var bar = Render<TabBar>();

        await Store.SetNameAsync("Arun Kumar");

        Assert.Equal("AK", bar.Find(".me").TextContent);
    }

    [Fact]
    public async Task Signed_in_the_Google_photo_is_in_the_tab_and_on_top_of_Settings()
    {
        Cloud.Account = new("uid-1", "Rahgul Kumar", "r@example.com", "https://photos.example/me.jpg");
        var bar = Render<TabBar>();

        await Sync.SignInAsync();

        var img = bar.Find(".me img");
        Assert.Equal("https://photos.example/me.jpg", img.GetAttribute("src"));
        Assert.Equal("no-referrer", img.GetAttribute("referrerpolicy"));
        var cut = Render<Settings>();
        Assert.Equal("https://photos.example/me.jpg", cut.Find(".avatar img").GetAttribute("src"));
        Assert.Contains("r@example.com", cut.Find(".profile").TextContent);
    }
}

public class SampleDataSyncTests : AppTestContext
{
    // starts with the six sample habits on the device, like someone who tapped "Explore with sample habits"

    [Fact]
    public async Task Samples_never_reach_a_new_account()
    {
        await Sync.SignInAsync();

        Assert.Empty(Store.Active);
        Assert.DoesNotContain("s-read", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Signing_in_shows_only_the_accounts_habits()
    {
        Cloud.Docs["uid-1"] = """{"onboarded":true,"updatedAt":1,"habits":[{"id":"abc123","name":"Walk","icon":"check","days":[0,1,2,3,4,5,6],"createdOn":"2026-11-01"}],"counts":{}}""";

        await Sync.SignInAsync();

        Assert.Equal(["Walk"], Store.Active.Select(h => h.Name));
        Assert.DoesNotContain("s-", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Own_habits_added_next_to_samples_are_kept()
    {
        await Store.AddAsync("Stretch", "activity", null, Habit.EveryDay);

        await Sync.SignInAsync();

        Assert.Equal(["Stretch"], Store.Active.Select(h => h.Name));
        Assert.Contains("Stretch", Cloud.Docs["uid-1"]);
    }

    [Fact]
    public async Task Settings_hides_sample_loading_when_signed_in()
    {
        await Sync.SignInAsync();

        var cut = Render<DataSettings>();

        Assert.DoesNotContain("Load sample habits", cut.Markup);
    }
}

public class BrandTests : AppTestContext
{
    [Fact]
    public void Welcome_shows_the_enso_name_logo_and_tagline()
    {
        var cut = Render<Welcome>();

        Assert.Equal("Ensō", cut.Find(".hero-title").TextContent);
        Assert.Equal("Small steps, full circle.", cut.Find(".hero-tag").TextContent);
        Assert.NotNull(cut.Find("svg.logo[aria-label='Ensō']"));
    }

    [Fact]
    public async Task The_account_photo_is_there_at_the_next_start_before_Google_answers()
    {
        Cloud.Account = new CloudUser("uid-1", "Arun Kumar", "a@example.com", "https://photos.example/a.jpg");
        Cloud.PhotoData = "data:image/jpeg;base64,AAAA";
        await Sync.SignInAsync();
        Assert.Equal("data:image/jpeg;base64,AAAA", Sync.Photo);

        // the next start: the device copy is loaded, nobody is signed in yet
        var store = new HabitStore(Clock, Browser);
        var sync = new CloudSync(store, new FakeCloud());
        await store.EnsureLoadedAsync();
        Assert.Null(sync.User);
        Assert.Equal("data:image/jpeg;base64,AAAA", sync.Photo);

        await Sync.SignOutAsync(); // leaves nothing of the account behind
        Assert.Null(Sync.Photo);
        Assert.Equal("", Browser.Storage["ss-account-photo"]);
    }
}
