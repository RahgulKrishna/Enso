// Decides which reminders are due. Pure functions, no Firebase: tested by plan.test.mjs.
//
// A habit's reminder is due when, in the user's time zone:
//   - today is one of the habit's days (and on or after the day it was created), it isn't archived,
//   - the reminder time has passed, but by no more than LATE_LIMIT minutes (scheduled runs can be late),
//   - it wasn't already sent today, and the habit isn't done yet.
//   - a repeating reminder (repeatHours, repeatUntil: "every 2 hours till 21:00") is due at each of its times,
//     each sent once, and stops once the habit is done.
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

const hhmm = m => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;

/** Minutes of the day a reminder comes: the first, then every few hours up to the end (never past midnight). */
export function reminderTimes(first, repeatHours, until) {
    if (!(repeatHours > 0) || until === null || until <= first) return [first];
    const times = [];
    for (let m = first; m <= until && m < 24 * 60; m += repeatHours * 60) times.push(m);
    return times;
}

/**
 * @param data   the app's saved data (users/{uid}/state/main → json, parsed)
 * @param local  result of localTime()
 * @param sent   { habitId: "yyyy-MM-dd" or "yyyy-MM-dd@HH:mm" } of the last reminder sent
 * @returns      [{ habit, count, target, key }]   key: what to save in sent once it's sent
 */
export function dueReminders(data, local, sent = {}) {
    const due = dueOn(data, local, sent);
    if (local.minutes > LATE_LIMIT) return due;
    // just after midnight: a reminder from late last evening may still be waiting for this run
    const yesterday = {
        date: new Date(Date.parse(local.date) - 24 * 60 * 60 * 1000).toISOString().slice(0, 10),
        weekday: (local.weekday + 6) % 7,
        minutes: local.minutes + 24 * 60,
    };
    const known = habit => due.some(d => d.habit.id === habit.id) || String(sent[habit.id] ?? '').startsWith(local.date);
    return [...due, ...dueOn(data, yesterday, sent).filter(d => !known(d.habit))];
}

function dueOn(data, local, sent) {
    const due = [];
    for (const habit of data?.habits ?? []) {
        const at = minutesOf(habit.reminder);
        if (at === null || habit.archived) continue;
        if (!(habit.days ?? []).map(dayNumber).includes(local.weekday)) continue;
        if (habit.createdOn && habit.createdOn > local.date) continue;
        if ((habit.rests ?? []).includes(local.date)) continue;   // a rest day: no nudge
        const times = reminderTimes(at, habit.repeatHours, minutesOf(habit.repeatUntil));
        const slot = times.filter(t => t <= local.minutes).length - 1;   // the latest time that has passed
        if (slot < 0) continue;
        const late = local.minutes - times[slot];
        const limit = times.length > 1 ? Math.min(LATE_LIMIT, habit.repeatHours * 60) : LATE_LIMIT;
        if (late > limit) continue;
        // the first time of the day is marked with the date alone, as before repeats existed
        const key = slot === 0 ? local.date : `${local.date}@${hhmm(times[slot])}`;
        if (sent[habit.id] === key) continue;
        const target = Math.max(1, habit.target || 1);
        const count = data.counts?.[local.date]?.[habit.id] ?? 0;
        if (count >= target) continue;
        due.push({ habit, count, target, key });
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
