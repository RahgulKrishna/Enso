using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>What happened to a reminder: it rang, was snoozed, answered, or never came.</summary>
public enum ReminderMark { Rang, Snoozed, Will, NotToday, Missed }

/// <param name="Minutes">For a snooze: how long.</param>
public sealed record ReminderEvent(ReminderMark Mark, DateTime At, int Minutes = 0);

/// <summary>One reminder of one habit: when it was due, and everything that happened to it.</summary>
public sealed class ReminderEntry
{
    public string HabitId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "bell";
    public DateTime Due { get; set; }
    public List<ReminderEvent> Events { get; set; } = [];

    /// <summary>Answered (or never came): later events belong to a new reminder.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Closed => Events.Any(e => e.Mark is ReminderMark.Will or ReminderMark.NotToday or ReminderMark.Missed);
}

/// <summary>
/// The phone's reminder history: today's and yesterday's reminders, for Settings → Reminders.
/// Saved on the phone; older days are dropped.
/// </summary>
public sealed class ReminderLog
{
    public List<ReminderEntry> Entries { get; set; } = [];

    /// <summary>A reminder went off. <paramref name="again"/>: a snoozed one, ringing again.</summary>
    public void Rang(Habit habit, DateTime due, DateTime now, bool again = false)
    {
        var entry = again ? Open(habit.Id, now) : null;
        entry ??= Entries.FirstOrDefault(e => e.HabitId == habit.Id && e.Due == due && !e.Closed);
        if (entry is null)
        {
            entry = new ReminderEntry { HabitId = habit.Id, Name = habit.Name, Icon = habit.Icon, Due = due };
            Entries.Add(entry);
        }
        entry.Events.Add(new(ReminderMark.Rang, now));
        Trim(now);
    }

    public void Snoozed(string habitId, int minutes, DateTime now) =>
        Open(habitId, now)?.Events.Add(new(ReminderMark.Snoozed, now, minutes));

    /// <summary>"I will" (<paramref name="will"/>) or "Not today".</summary>
    public void Answered(string habitId, bool will, DateTime now) =>
        Open(habitId, now)?.Events.Add(new(will ? ReminderMark.Will : ReminderMark.NotToday, now));

    /// <summary>The phone dropped this reminder: it was due, and never rang.</summary>
    public void Missed(Habit habit, DateTime due, DateTime now)
    {
        Entries.Add(new ReminderEntry
        {
            HabitId = habit.Id, Name = habit.Name, Icon = habit.Icon, Due = due,
            Events = [new(ReminderMark.Missed, now)],
        });
        Trim(now);
    }

    /// <summary>The habit's latest reminder that's still waiting for an answer (from the last 12 hours).</summary>
    private ReminderEntry? Open(string habitId, DateTime now) =>
        Entries.LastOrDefault(e => e.HabitId == habitId && !e.Closed && e.Due > now.AddHours(-12));

    /// <summary>When a snoozed reminder asks again, if that's still to come: the phone forgets it when it restarts.</summary>
    public DateTime? SnoozedUntil(string habitId, DateTime now) =>
        Open(habitId, now)?.Events.LastOrDefault() is { Mark: ReminderMark.Snoozed } last && last.At.AddMinutes(last.Minutes) is var at && at > now
            ? at : null;

    /// <summary>
    /// The day the habit's open reminder is about: one from 11:50 PM answered after midnight is still about the day
    /// before, and "30 min before 12:10 AM" about the day after. Today when nothing is open.
    /// </summary>
    public DateOnly DayOf(string habitId, int remindBefore, DateTime now) =>
        DateOnly.FromDateTime(Open(habitId, now)?.Due.AddMinutes(remindBefore) ?? now);

    /// <summary>
    /// Only the reminders of habits that are on this device now, and test alarms: a habit that left with a sign-out,
    /// Erase all data or a delete has no rows.
    /// </summary>
    public ReminderLog Of(Func<string, bool> isHere) =>
        new() { Entries = Entries.Where(e => e.HabitId == AlarmText.TestId || isHere(e.HabitId)).ToList() };

    /// <summary>Only today and yesterday are kept.</summary>
    private void Trim(DateTime now) => Entries.RemoveAll(e => e.Due.Date < now.Date.AddDays(-1));
}

/// <summary>How a reminder ended up, for the list.</summary>
public enum ReminderState
{
    /// <summary>Later today.</summary>
    NotYet,
    /// <summary>Rang, no answer yet.</summary>
    Waiting,
    Will,
    NotToday,
    /// <summary>Checked in on the Today page instead.</summary>
    Done,
    /// <summary>The phone dropped it.</summary>
    Missed,
}

/// <param name="Again">A snoozed reminder that rings again at this time.</param>
public sealed record ReminderRow(string HabitId, string Name, string Icon, DateTime At, bool Rang, int Snoozes, ReminderState State, DateTime? Again = null);

public static class ReminderRows
{
    /// <summary>A day's reminders, newest first. Today also lists the ones still to come.</summary>
    public static IReadOnlyList<ReminderRow> For(ReminderLog log, AlarmBook book, DateTime now, DateOnly day, Func<string, DateOnly, bool> isDone)
    {
        var rows = new List<ReminderRow>();
        foreach (var e in log.Entries.Where(e => DateOnly.FromDateTime(e.Due) == day))
        {
            var snoozes = e.Events.Where(x => x.Mark == ReminderMark.Snoozed).ToList();
            var state = e.Events.LastOrDefault(x => x.Mark is ReminderMark.Will or ReminderMark.NotToday or ReminderMark.Missed)?.Mark switch
            {
                ReminderMark.Will => ReminderState.Will,
                ReminderMark.NotToday => ReminderState.NotToday,
                ReminderMark.Missed => ReminderState.Missed,
                _ => isDone(e.HabitId, day) ? ReminderState.Done : ReminderState.Waiting,
            };
            // snoozed and not answered yet: when it asks again
            DateTime? again = null;
            if (state == ReminderState.Waiting && e.Events.Count > 0 && e.Events[^1] is { Mark: ReminderMark.Snoozed } last
                && last.At.AddMinutes(last.Minutes) > now)
                again = last.At.AddMinutes(last.Minutes);
            rows.Add(new(e.HabitId, e.Name, e.Icon, e.Due, e.Events.Any(x => x.Mark == ReminderMark.Rang), snoozes.Count, state, again));
        }
        if (day == DateOnly.FromDateTime(now))
        {
            foreach (var h in book.Habits)
            {
                if (book.Next(h.Id, now) is { } next && DateOnly.FromDateTime(next) == day
                    && !log.Entries.Any(e => e.HabitId == h.Id && e.Due == next))
                    rows.Add(new(h.Id, h.Name, h.Icon, next, false, 0, ReminderState.NotYet));
            }
        }
        return rows.OrderByDescending(r => r.At).ToList();
    }
}
