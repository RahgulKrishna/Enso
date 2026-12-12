using System.Globalization;
using System.Text.Json.Serialization;
using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>What is saved on the device (and later in Firestore). Version it so the format can change safely.</summary>
/// <remarks>
/// v1 stored <see cref="Done"/> (date → habit ids). v2 stores <see cref="Counts"/> (date → habit id → taps)
/// so a habit can have a goal like "8 glasses". v1 data is migrated on load.
/// </remarks>
public sealed class StoredData
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public bool Onboarded { get; set; }
    public string? Name { get; set; }
    public bool SoundsOn { get; set; } = true;
    public string Theme { get; set; } = "system";
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Monday;

    /// <summary>Start of the week whose recap was closed ("yyyy-MM-dd"), so it isn't shown again.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecapSeen { get; set; }

    /// <summary>Currency for money saved on habits to quit ("INR", "USD"…); null = from the phone's region.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency { get; set; }

    /// <summary>When this data last changed, in Unix milliseconds. The newer copy wins when devices sync.</summary>
    public long UpdatedAt { get; set; }

    /// <summary>The Google account (Firebase uid) this device copy belongs to, if any.</summary>
    public string? LinkedUid { get; set; }

    public List<StoredHabit> Habits { get; set; } = [];

    /// <summary>Taps by date ("yyyy-MM-dd") → habit id → count.</summary>
    public Dictionary<string, Dictionary<string, int>> Counts { get; set; } = [];

    /// <summary>v1 only: done check-ins by date → habit ids. Read for migration, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<string>>? Done { get; set; }
}

public sealed class StoredHabit
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? Note { get; set; }
    public List<DayOfWeek> Days { get; set; } = [];
    public string CreatedOn { get; set; } = "";
    public bool Archived { get; set; }
    public int Order { get; set; }
    public int Target { get; set; } = 1;
    public string? Unit { get; set; }

    /// <summary>Reminder time "HH:mm" (local), or null. The reminder sender reads this from Firestore.</summary>
    public string? Reminder { get; set; }

    /// <summary>Phone app: minutes before <see cref="Reminder"/> to ask (0 = on time).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RemindBefore { get; set; }

    /// <summary>Phone app: ring a full-screen alarm instead of a notification.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Alarm { get; set; }

    /// <summary>The reminder comes again every this many hours (0 = once a day). The reminder sender reads this too.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RepeatHours { get; set; }

    /// <summary>The last repeated reminder, "HH:mm", or null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RepeatUntil { get; set; }

    /// <summary>A habit to quit: the day the current run began ("yyyy-MM-dd"); null for a habit to build.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QuitSince { get; set; }

    /// <summary>A habit to quit: the longest earlier run, in days.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BestRun { get; set; }

    /// <summary>A habit to quit: how many runs began (0 when not saved means 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Starts { get; set; }

    /// <summary>A habit to quit: the days it slipped ("yyyy-MM-dd"), or null when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Slips { get; set; }

    /// <summary>A habit to quit: the first day without it ("yyyy-MM-dd"), kept through slips.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QuitFrom { get; set; }

    /// <summary>A habit to quit: what it cost a day (0 = not set).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double CostPerDay { get; set; }

    /// <summary>Rest days ("yyyy-MM-dd"), or null when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Rests { get; set; }

    public Habit ToHabit() => new(Id, Name, Icon, Note, Days.ToHashSet(),
        DateOnly.ParseExact(CreatedOn, "yyyy-MM-dd"), Archived, Order,
        Math.Clamp(Target, 1, Habit.MaxTarget), Unit,
        TimeOnly.TryParseExact(Reminder, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null,
        Rests is { Count: > 0 } ? Rests.Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet() : null,
        Habit.RemindBeforeChoices.Contains(RemindBefore) ? RemindBefore : 0, Alarm,
        RepeatHours > 0 && TimeOnly.TryParseExact(RepeatUntil, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var until)
            ? ReminderRepeat.Clean(new(RepeatHours, until), at) : null,
        DateOnly.TryParseExact(QuitSince, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var since) ? since : null,
        Math.Max(0, BestRun), Math.Max(1, Starts),
        Slips is { Count: > 0 } ? Slips.Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet() : null,
        double.IsFinite(CostPerDay) && CostPerDay > 0 ? CostPerDay : 0,
        DateOnly.TryParseExact(QuitFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ? from : null);

    public static StoredHabit From(Habit h) => new()
    {
        Id = h.Id,
        Name = h.Name,
        Icon = h.Icon,
        Note = h.Note,
        Days = h.Days.OrderBy(d => d).ToList(),
        CreatedOn = h.CreatedOn.ToString("yyyy-MM-dd"),
        Archived = h.Archived,
        Order = h.Order,
        Target = h.Target,
        Unit = h.Unit,
        Reminder = h.Reminder?.ToString("HH:mm", CultureInfo.InvariantCulture),
        Rests = h.Rests is { Count: > 0 } ? h.Rests.Order().Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList() : null,
        RemindBefore = h.RemindBefore,
        Alarm = h.Alarm,
        RepeatHours = h.Repeat?.Hours ?? 0,
        RepeatUntil = h.Repeat?.Until.ToString("HH:mm", CultureInfo.InvariantCulture),
        QuitSince = h.QuitSince?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        BestRun = h.BestRun,
        Starts = h.IsQuit ? h.Starts : 0,
        Slips = h.Slips is { Count: > 0 } ? h.Slips.Order().Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList() : null,
        CostPerDay = h.CostPerDay,
        QuitFrom = h.QuitStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(StoredData))]
internal sealed partial class StoredDataJson : JsonSerializerContext;

/// <summary>Combines two copies of the data so nothing is lost (used the first time a device signs in).</summary>
public static class StoredDataMerge
{
    /// <summary>
    /// Settings come from <paramref name="remote"/>. Habits are the union by id (remote wins for a habit both have).
    /// For each habit and day the higher tap count is kept.
    /// </summary>
    public static StoredData Merge(StoredData local, StoredData remote)
    {
        var habits = remote.Habits.ToList();
        var known = habits.Select(h => h.Id).ToHashSet();
        var nextOrder = habits.Count == 0 ? 0 : habits.Max(h => h.Order) + 1;
        foreach (var h in local.Habits.Where(h => !known.Contains(h.Id)).OrderBy(h => h.Order))
        {
            h.Order = nextOrder++;
            habits.Add(h);
        }

        var counts = new Dictionary<string, Dictionary<string, int>>();
        foreach (var source in new[] { remote.Counts, local.Counts })
            foreach (var (date, perHabit) in source)
            {
                var day = counts.TryGetValue(date, out var d) ? d : counts[date] = [];
                foreach (var (id, n) in perHabit)
                    day[id] = Math.Max(day.GetValueOrDefault(id), n);
            }

        return new StoredData
        {
            Onboarded = local.Onboarded || remote.Onboarded,
            Name = string.IsNullOrWhiteSpace(remote.Name) ? local.Name : remote.Name,
            SoundsOn = remote.SoundsOn,
            Theme = remote.Theme,
            WeekStart = remote.WeekStart,
            Currency = remote.Currency ?? local.Currency,
            RecapSeen = string.CompareOrdinal(remote.RecapSeen, local.RecapSeen) >= 0 ? remote.RecapSeen : local.RecapSeen,
            UpdatedAt = Math.Max(local.UpdatedAt, remote.UpdatedAt),
            LinkedUid = local.LinkedUid,
            Habits = habits,
            Counts = counts,
        };
    }
}
