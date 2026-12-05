// Decides which reminders are due. Pure functions, no Firebase: tested by plan.test.mjs.
//
// A habit's reminder is due when, in the user's time zone:
//   - today is one of the habit's days (and on or after the day it was created), it isn't archived,
//   - the reminder time has passed, but by no more than LATE_LIMIT minutes (scheduled runs can be late),
//   - it wasn't already sent today, and the habit isn't done yet.
//   - it isn't a rest day the user took for that habit.

export const LATE_LIMIT = 90;

const DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

/** Local date "yyyy-MM-dd", weekday 0-6 (0 = Sunday) and minutes since midnight in a time zone. */
export function localTime(now, timeZone) {
    const parts = Object.fromEntries(new Intl.DateTimeFormat('en-US', {
        timeZone, year: 'numeric', month: '2-digit', day: '2-digit',
        hour: '2-digit', minute: '2-digit', weekday: 'long', hourCycle: 'h23',
    }).formatToParts(now).map(p => [p.type, p.value]));
    return {
        date: `${parts.year}-${parts.month}-${parts.day}`,
        weekday: DAY_NAMES.indexOf(parts.weekday),
        minutes: Number(parts.hour) * 60 + Number(parts.minute),
    };
}

/** Days are saved as names ("Monday") or numbers (1). */
const dayNumber = d => typeof d === 'number' ? d : DAY_NAMES.indexOf(d);

const minutesOf = hhmm => {
    const m = /^(\d{2}):(\d{2})$/.exec(hhmm || '');
    return m ? Number(m[1]) * 60 + Number(m[2]) : null;
};

/**
 * @param data   the app's saved data (users/{uid}/state/main → json, parsed)
 * @param local  result of localTime()
 * @param sent   { habitId: "yyyy-MM-dd" } of reminders already sent
 * @returns      [{ habit, count, target }]
 */
export function dueReminders(data, local, sent = {}) {
    const due = [];
    for (const habit of data?.habits ?? []) {
        const at = minutesOf(habit.reminder);
        if (at === null || habit.archived) continue;
        if (!(habit.days ?? []).map(dayNumber).includes(local.weekday)) continue;
        if (habit.createdOn && habit.createdOn > local.date) continue;
        if ((habit.rests ?? []).includes(local.date)) continue;   // a rest day: no nudge
        const late = local.minutes - at;
        if (late < 0 || late > LATE_LIMIT) continue;
        if (sent[habit.id] === local.date) continue;
        const target = Math.max(1, habit.target || 1);
        const count = data.counts?.[local.date]?.[habit.id] ?? 0;
        if (count >= target) continue;
        due.push({ habit, count, target });
    }
    return due;
}

/** The notification text. Calm, short, no guilt. */
export function message({ habit, count, target }) {
    const title = habit.name;
    if (target > 1) {
        const unit = habit.unit || 'times';
        return { title, body: count === 0 ? `0 of ${target} ${unit} so far today.` : `${count} of ${target} ${unit} so far. Keep going.` };
    }
    return { title, body: habit.note ? `${habit.note} · one small step for today.` : 'One small step for today.' };
}
