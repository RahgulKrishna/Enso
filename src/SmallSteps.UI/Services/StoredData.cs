using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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

/// <summary>
/// Dates as they're saved, "yyyy-MM-dd" in the calendar the whole world shares. Without this a phone set to Thai or
/// Arabic writes its own calendar's year (2569 for 2026), which no other device, widget or reminder can read.
/// </summary>
internal static class SavedDate
{
    public static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryRead(string? text, out DateOnly day)
    {
        day = default;
        var parts = text?.Split('-') ?? [];
        if (parts.Length != 3 || parts[0].Length != 4 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var date))
            return false;
        // a year of another calendar: saved by a version before 1.1.66 on a phone that uses it
        Calendar calendar = year switch
        {
            >= 2400 and < 2800 => new ThaiBuddhistCalendar(),
            >= 1380 and < 1421 => new PersianCalendar(),
            >= 1421 and < 1500 => new UmAlQuraCalendar(),
            _ => new GregorianCalendar(),
        };
        try
        {
            day = DateOnly.FromDateTime(calendar.ToDateTime(year, month, date, 0, 0, 0, 0));
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false; // no such day
        }
    }

    public static DateOnly Read(string text) =>
        TryRead(text, out var day) ? day : throw new FormatException($"Not a date: {text}");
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

    /// <summary>The days and goal it had before each edit, oldest first, or null when never edited.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<StoredRule>? Before { get; set; }

    public Habit ToHabit() => new(Id, Name, Icon, Note, Days.ToHashSet(),
        SavedDate.Read(CreatedOn), Archived, Order,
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
        DateOnly.TryParseExact(QuitFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ? from : null,
        Before is { Count: > 0 } ? Before.Select(r => new HabitRule(DateOnly.ParseExact(r.Until, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            r.Days.ToHashSet(), Math.Clamp(r.Target, 1, Habit.MaxTarget), r.Unit)).OrderBy(r => r.Until).ToList() : null);

    public static StoredHabit From(Habit h) => new()
    {
        Id = h.Id,
        Name = h.Name,
        Icon = h.Icon,
        Note = h.Note,
        Days = h.Days.OrderBy(d => d).ToList(),
        CreatedOn = SavedDate.Text(h.CreatedOn),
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
        Before = h.Before is { Count: > 0 } ? h.Before.Select(r => new StoredRule
        {
            Until = r.Until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Days = r.Days.OrderBy(d => d).ToList(),
            Target = r.Target,
            Unit = r.Unit,
        }).ToList() : null,
    };
}

/// <summary>What a habit asked for until a day it was edited.</summary>
public sealed class StoredRule
{
    public string Until { get; set; } = "";
    public List<DayOfWeek> Days { get; set; } = [];
    public int Target { get; set; } = 1;
    public string? Unit { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(StoredData))]
internal sealed partial class StoredDataJson : JsonSerializerContext;

/// <summary>Combines two copies of the data so nothing is lost.</summary>
public static class StoredDataMerge
{
    // changed together, so they're kept together
    private static readonly string[][] Groups = [["days", "target", "unit", "before"], ["quitSince", "bestRun", "starts", "slips", "quitFrom"]];

    /// <summary>
    /// Two devices changed the account's data since both had <paramref name="was"/>: every change is kept. Where both
    /// changed the same thing, the newer copy decides; a day counted on both keeps the higher count. A habit deleted on
    /// one side goes, unless the other side edited it.
    /// </summary>
    public static StoredData Merge(StoredData was, StoredData local, StoredData remote)
    {
        var localNewer = local.UpdatedAt >= remote.UpdatedAt;
        var merged = Three(Settings(was), Settings(local), Settings(remote), localNewer).Deserialize(StoredDataJson.Default.StoredData)!;
        merged.Version = StoredData.CurrentVersion;
        merged.LinkedUid = local.LinkedUid;
        merged.UpdatedAt = Math.Max(local.UpdatedAt, remote.UpdatedAt) + 1;

        var (a, l, r) = (ById(was), ById(local), ById(remote));
        var only = new Dictionary<string, StoredData>(); // a habit kept from one side: its history comes from there too
        foreach (var id in remote.Habits.Concat(local.Habits).Select(h => h.Id).Distinct())
        {
            var (before, here, there) = (a.GetValueOrDefault(id), l.GetValueOrDefault(id), r.GetValueOrDefault(id));
            JsonObject? kept;
            if (here is not null && there is not null)
                kept = Three(before ?? [], here, there, localNewer);
            else
            {
                kept = here ?? there;
                if (before is not null && JsonNode.DeepEquals(before, kept))
                    continue; // deleted on the other side
                only[id] = here is not null ? local : remote;
            }
            merged.Habits.Add(kept!.Deserialize(StoredDataJson.Default.StoredHabit)!);
        }

        foreach (var date in remote.Counts.Keys.Concat(local.Counts.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            var day = new Dictionary<string, int>();
            foreach (var h in merged.Habits)
            {
                var n = only.TryGetValue(h.Id, out var side) ? Count(side, date, h.Id)
                    : Pick(Count(was, date, h.Id), Count(local, date, h.Id), Count(remote, date, h.Id), localNewer);
                if (n > 0)
                    day[h.Id] = n;
            }
            if (day.Count > 0)
                merged.Counts[date] = day;
        }
        return merged;
    }

    private static int Count(StoredData data, string date, string id) =>
        data.Counts.TryGetValue(date, out var day) ? day.GetValueOrDefault(id) : 0;

    private static int Pick(int was, int local, int remote, bool localNewer) =>
        local == was ? remote : remote == was ? local
        : local > was && remote > was ? Math.Max(local, remote)
        : localNewer ? local : remote;

    private static JsonObject Settings(StoredData data)
    {
        var node = JsonSerializer.SerializeToNode(data, StoredDataJson.Default.StoredData)!.AsObject();
        foreach (var key in new[] { "habits", "counts", "done", "updatedAt", "linkedUid", "version" })
            node.Remove(key);
        return node;
    }

    private static Dictionary<string, JsonObject> ById(StoredData data)
    {
        var all = new Dictionary<string, JsonObject>();
        foreach (var h in data.Habits)
            all[h.Id] = JsonSerializer.SerializeToNode(h, StoredDataJson.Default.StoredHabit)!.AsObject();
        return all;
    }

    /// <summary>Field by field: the side that changed it wins, the newer one when both did.</summary>
    private static JsonObject Three(JsonObject was, JsonObject local, JsonObject remote, bool localNewer)
    {
        var merged = new JsonObject();
        foreach (var key in remote.Select(p => p.Key).Concat(local.Select(p => p.Key)).Distinct())
        {
            var keys = Groups.FirstOrDefault(g => g.Contains(key)) ?? [key];
            bool Same(JsonObject x, JsonObject y) => keys.All(k => JsonNode.DeepEquals(x[k], y[k]));
            JsonNode? value;
            if (key == "rests" && !Same(local, was) && !Same(remote, was))
                value = Days(was[key], local[key], remote[key]);
            else
                value = (Same(local, was) ? remote : Same(remote, was) ? local : localNewer ? local : remote)[key]?.DeepClone();
            if (value is not null)
                merged[key] = value;
        }
        return merged;
    }

    /// <summary>Rest days: the ones added on either side, without the ones taken away on either.</summary>
    private static JsonArray? Days(JsonNode? was, JsonNode? local, JsonNode? remote)
    {
        static HashSet<string> Set(JsonNode? n) => n is JsonArray days ? days.Select(d => d!.GetValue<string>()).ToHashSet() : [];
        var (a, l, r) = (Set(was), Set(local), Set(remote));
        var kept = l.Union(r).Where(d => !a.Contains(d) || l.Contains(d) && r.Contains(d)).Order(StringComparer.Ordinal).ToList();
        return kept.Count == 0 ? null : new JsonArray(kept.Select(d => (JsonNode?)JsonValue.Create(d)).ToArray());
    }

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
