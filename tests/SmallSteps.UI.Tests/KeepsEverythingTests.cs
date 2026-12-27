using System.Text.Json;
using SmallSteps.Core;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>Two devices on one account: no change made on either is lost.</summary>
public class TwoDevicesTests : AppTestContext
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    public TwoDevicesTests() : base(withSamples: false) { }

    /// <summary>What the other device saves: the account's data with a change made to it.</summary>
    private string Other(Action<StoredData> change)
    {
        var data = HabitStore.Parse(Cloud.Docs["uid-1"])!;
        change(data);
        data.UpdatedAt += 10;
        return JsonSerializer.Serialize(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        });
    }

    private async Task<(Habit Read, Habit Gym)> SignedInAsync()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var gym = await Store.AddAsync("Gym", "dumbbell", null, Habit.EveryDay);
        await Sync.SignInAsync();
        return (read, gym);
    }

    [Fact]
    public async Task A_tap_before_the_account_has_loaded_keeps_the_other_devices_changes()
    {
        var (read, _) = await SignedInAsync();
        var cloud = new FakeCloud();
        cloud.Docs["uid-1"] = Other(d => d.Habits[1].Name = "Swim"); // made on the website while this phone was closed

        // the phone opens again: a tap comes first, then Google answers
        var store = new HabitStore(Clock, Browser);
        var sync = new CloudSync(store, cloud) { UploadDelay = TimeSpan.Zero };
        await store.EnsureLoadedAsync();
        await store.TapAsync(read.Id, Today);
        await sync.SignInAsync();

        Assert.Equal(["Read", "Swim"], store.Active.Select(h => h.Name));
        Assert.True(store.IsDone(read.Id, Today));
        var account = HabitStore.Parse(cloud.Docs["uid-1"])!;
        Assert.Contains(account.Habits, h => h.Name == "Swim");
        Assert.Equal(1, account.Counts["2026-12-03"][read.Id]);
        Assert.Equal(SyncState.Synced, sync.State);
    }

    [Fact]
    public async Task A_save_never_goes_over_a_copy_it_has_not_seen()
    {
        var (read, gym) = await SignedInAsync();
        Cloud.Docs["uid-1"] = Other(d => d.Counts["2026-12-03"] = new() { [gym.Id] = 1 }); // not heard of here yet

        await Store.TapAsync(read.Id, Today);

        var account = HabitStore.Parse(Cloud.Docs["uid-1"])!;
        Assert.Equal(2, account.Counts["2026-12-03"].Count);
        Assert.True(Store.IsDone(gym.Id, Today));
    }

    [Fact]
    public async Task Offline_changes_wait_and_join_the_others_once_there_is_a_connection()
    {
        var (read, gym) = await SignedInAsync();
        Cloud.Online = false;
        await Store.TapAsync(read.Id, Today);
        Assert.Equal(SyncState.Offline, Sync.State);
        Cloud.Docs["uid-1"] = Other(d => d.Habits.RemoveAll(h => h.Id == gym.Id));

        Cloud.Online = true;
        Store.Wake(); // back on screen

        Assert.Equal(SyncState.Synced, Sync.State);
        Assert.Equal(["Read"], Store.Active.Select(h => h.Name)); // deleted there: gone here too
        Assert.Equal(1, HabitStore.Parse(Cloud.Docs["uid-1"])!.Counts["2026-12-03"][read.Id]);
    }

    [Fact]
    public async Task Opened_offline_it_starts_once_there_is_a_connection()
    {
        Cloud.Online = false;
        await Sync.EnsureStartedAsync();
        Assert.False(Sync.Available);

        Cloud.Online = true;
        await Sync.SignInAsync();

        Assert.True(Sync.Available);
        Assert.NotNull(Sync.User);
    }

    [Fact]
    public async Task Signing_out_offline_leaves_the_last_changes_for_the_account()
    {
        var (read, _) = await SignedInAsync();
        Cloud.Online = false;
        await Store.TapAsync(read.Id, Today);

        await Sync.SignOutAsync();

        Assert.Empty(Store.Active);
        Assert.Equal(1, HabitStore.Parse(Cloud.Docs["uid-1"])!.Counts["2026-12-03"][read.Id]);
    }

    [Fact]
    public void Both_sides_of_one_habit_are_kept()
    {
        StoredHabit H(string name, string? reminder = null, List<string>? rests = null) =>
            new() { Id = "a", Name = name, Icon = "check", Days = [.. Habit.EveryDay], CreatedOn = "2026-11-01", Reminder = reminder, Rests = rests };
        var was = new StoredData { Habits = [H("Read", null, ["2026-12-01"])], Counts = new() { ["2026-12-02"] = new() { ["a"] = 1 } }, UpdatedAt = 5 };
        var local = new StoredData { Habits = [H("Read", "21:00", ["2026-12-01", "2026-12-03"])], Counts = new() { ["2026-12-02"] = new() { ["a"] = 3 } }, UpdatedAt = 9 };
        var remote = new StoredData { Name = "Arun", Habits = [H("Read a book", null, null)], Counts = [], UpdatedAt = 7 };

        var both = StoredDataMerge.Merge(was, local, remote);

        var habit = Assert.Single(both.Habits);
        Assert.Equal(("Read a book", "21:00"), (habit.Name, habit.Reminder));
        Assert.Equal(["2026-12-03"], habit.Rests); // one added here, one taken away there
        Assert.Equal(3, both.Counts["2026-12-02"]["a"]); // changed on both: the newer copy's
        Assert.Equal("Arun", both.Name);
        Assert.Equal(10, both.UpdatedAt);
    }
}

/// <summary>Editing a habit counts from today: the days before keep the goal and the weekdays they had.</summary>
public class EditKeepsHistoryTests : AppTestContext
{
    public EditKeepsHistoryTests() : base(withSamples: false) { }

    private async Task<Habit> TenDaysAsync(IReadOnlySet<DayOfWeek> days)
    {
        var habit = await Store.AddAsync("Read", "book-open", null, days);
        for (var i = 0; i < 10; i++)
        {
            if (days.Contains(Store.Today.DayOfWeek))
                await Store.TapAsync(habit.Id, Store.Today);
            Clock.Advance(TimeSpan.FromDays(1));
        }
        return habit;
    }

    [Fact]
    public async Task A_higher_goal_keeps_the_streak_and_the_past()
    {
        var habit = await TenDaysAsync(Habit.EveryDay);
        await Store.UpdateAsync(habit.Id, "Read", "book-open", null, Habit.EveryDay, 8, "pages");

        var now = Store.Get(habit.Id)!;
        Assert.Equal(10, Store.CurrentStreak(now));
        Assert.True(Store.IsDone(habit.Id, Store.Today.AddDays(-1)));
        await Store.TapAsync(habit.Id, Store.Today);
        Assert.False(Store.IsDone(habit.Id, Store.Today)); // 1 of 8
        Assert.Equal(1.0 / 8, Store.ProgressOn(habit.Id, Store.Today));

        // it's saved, and read back the same
        var again = HabitStore.Parse(Store.ExportJson())!.Habits.Single().ToHabit();
        Assert.Equal(1, again.TargetOn(Store.Today.AddDays(-1)));
        Assert.Equal(8, again.TargetOn(Store.Today));
    }

    [Fact]
    public async Task More_weekdays_keep_the_streak_and_changing_back_leaves_no_trace()
    {
        var habit = await TenDaysAsync(Habit.Weekdays); // Thu 3 to Sat 12 Dec: 7 weekdays
        await Store.UpdateAsync(habit.Id, "Read", "book-open", null, Habit.EveryDay);
        Assert.Equal(7, Store.CurrentStreak(Store.Get(habit.Id)!));

        await Store.UpdateAsync(habit.Id, "Read", "book-open", null, Habit.Weekdays);
        Assert.Null(Store.Get(habit.Id)!.Before);
    }

    [Fact]
    public async Task The_csv_has_free_days_for_a_habit_to_quit_and_no_rest_days()
    {
        var today = Store.Today;
        var quit = await Store.AddQuitAsync("No sugar", "ban", today.AddDays(-2));
        await Store.SlipOnAsync(quit.Id, today.AddDays(-1));
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.SetRestAsync(read.Id, today, true);

        Assert.Equal(["date,habit,count,goal,done", "2026-12-01,No sugar,1,1,1", "2026-12-02,No sugar,0,1,0"],
            Store.ExportCsv().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>What the phone does with an answer while the app is closed.</summary>
public class AnsweredRemindersTests : AppTestContext
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly DateTime Nine = new(2026, 12, 3, 9, 0, 0);

    public AnsweredRemindersTests() : base(withSamples: false) { }

    private async Task<(AlarmBook Book, string Id)> EveryTwoHoursAsync(int target)
    {
        var h = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, target, "glasses", new TimeOnly(9, 0), 0, true,
            new ReminderRepeat(2, new TimeOnly(21, 0)));
        return (AlarmBook.From(Store), h.Id);
    }

    [Fact]
    public async Task I_will_ends_the_day_only_once_the_goal_is_reached()
    {
        var (once, a) = await EveryTwoHoursAsync(1);
        once.Answered(a, Today, will: true);
        Assert.Equal(Nine.AddDays(1), once.Next(a, Nine));

        var (twice, b) = await EveryTwoHoursAsync(2);
        twice.Answered(b, Today, will: true);
        Assert.Equal(Nine.AddHours(2), twice.Next(b, Nine));
        twice.Answered(b, Today, will: true);
        Assert.Equal(Nine.AddDays(1), twice.Next(b, Nine));
    }

    [Fact]
    public async Task Not_today_ends_the_day_and_stays_when_the_app_saves_again()
    {
        var (book, id) = await EveryTwoHoursAsync(8);
        book.Answered(id, Today, will: false);
        Assert.Equal(Nine.AddDays(1), book.Next(id, Nine));

        var saved = AlarmBook.From(Store);
        saved.Carry(book, Today);
        Assert.Equal(Nine.AddDays(1), saved.Next(id, Nine));

        // a new time chosen after that counts today
        await Store.UpdateAsync(id, "Water", "droplet", null, Habit.EveryDay, 8, "glasses", new TimeOnly(20, 0));
        var changed = AlarmBook.From(Store);
        changed.Carry(book, Today);
        Assert.Equal(Nine.AddHours(11), changed.Next(id, Nine));
    }

    [Fact]
    public void Answered_after_midnight_it_is_still_about_the_evening_before()
    {
        var habit = new Habit("a", "Sleep", "moon", null, Habit.EveryDay, Today);
        var log = new ReminderLog();
        var due = new DateTime(2026, 12, 3, 23, 50, 0);
        log.Rang(habit, due, due);

        Assert.Equal(Today, log.DayOf("a", 0, due.AddMinutes(20)));
        Assert.Equal(Today.AddDays(1), log.DayOf("a", 30, due.AddMinutes(5))); // "30 min before" 12:20 AM
        log.Answered("a", true, due.AddMinutes(20));
        Assert.Equal(Today.AddDays(1), log.DayOf("a", 0, due.AddMinutes(30))); // nothing open: today
    }

    [Fact]
    public async Task The_widget_leaves_out_a_rest_day_and_keeps_yesterdays_bar_after_a_tap()
    {
        var read = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var gym = await Store.AddAsync("Gym", "dumbbell", null, Habit.EveryDay);
        await Store.TapAsync(read.Id, Today);
        await Store.SetRestAsync(gym.Id, Today, true);
        var book = WidgetBook.From(Store);
        Assert.Equal("All done for today", WidgetBook.TitleText(book.On(Today)));

        Assert.True(book.Tap(gym.Id, Today.AddDays(1)));

        var bars = book.ProgressOn(Today.AddDays(1)).Week; // from Monday
        Assert.Equal(1.0, bars[3].Part);
        Assert.Equal(0.5, bars[4].Part);
    }
}
