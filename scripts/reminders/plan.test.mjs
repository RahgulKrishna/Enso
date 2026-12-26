import { test } from 'node:test';
import assert from 'node:assert/strict';
import { dueReminders, localTime, message, reminderTimes } from './plan.mjs';

const water = { id: 'w', name: 'Drink water', days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'], createdOn: '2026-11-01', target: 8, unit: 'glasses', reminder: '10:00' };
const read = { id: 'r', name: 'Read', note: '20 min', days: [1, 2, 3, 4, 5], createdOn: '2026-11-01', target: 1, reminder: '21:30' };

// Thursday 3 Dec 2026
const at = (hh, mm) => ({ date: '2026-12-03', weekday: 4, minutes: hh * 60 + mm });

test('local time follows the time zone', () => {
    const now = new Date('2026-12-03T04:40:00Z');                 // 10:10 in India
    assert.deepEqual(localTime(now, 'Asia/Kolkata'), { date: '2026-12-03', weekday: 4, minutes: 10 * 60 + 10 });
    assert.equal(localTime(now, 'America/Los_Angeles').date, '2026-12-02'); // still yesterday there
});

test('due once the time has passed, not before', () => {
    const data = { habits: [water], counts: {} };
    assert.equal(dueReminders(data, at(9, 59)).length, 0);
    assert.equal(dueReminders(data, at(10, 0)).length, 1);
    assert.equal(dueReminders(data, at(11, 20)).length, 1);       // a late run still sends
    assert.equal(dueReminders(data, at(11, 31)).length, 0);       // too late: skip rather than nag at night
});

test('not sent twice the same day', () => {
    const data = { habits: [water], counts: {} };
    assert.equal(dueReminders(data, at(10, 15), { w: '2026-12-03' }).length, 0);
    assert.equal(dueReminders(data, at(10, 15), { w: '2026-12-02' }).length, 1);
});

test('skipped when done, sent when only partly done', () => {
    assert.equal(dueReminders({ habits: [water], counts: { '2026-12-03': { w: 8 } } }, at(10, 5)).length, 0);
    const [due] = dueReminders({ habits: [water], counts: { '2026-12-03': { w: 3 } } }, at(10, 5));
    assert.equal(due.count, 3);
    assert.deepEqual(message(due), { title: 'Drink water', body: '3 of 8 glasses so far. Keep going.' });
});

test('only on the habit\'s days, not archived, not before it existed', () => {
    const saturday = { date: '2026-12-05', weekday: 6, minutes: 21 * 60 + 40 };
    assert.equal(dueReminders({ habits: [read] }, saturday).length, 0);
    assert.equal(dueReminders({ habits: [read] }, at(21, 40)).length, 1);
    assert.equal(dueReminders({ habits: [{ ...read, archived: true }] }, at(21, 40)).length, 0);
    assert.equal(dueReminders({ habits: [{ ...read, createdOn: '2026-12-04' }] }, at(21, 40)).length, 0);
    assert.equal(dueReminders({ habits: [{ ...read, reminder: null }] }, at(21, 40)).length, 0);
});

test('message for a once-a-day habit uses its note', () => {
    assert.deepEqual(message({ habit: read, count: 0, target: 1 }), { title: 'Read', body: '20 min · one small step for today.' });
});

test('no reminder on a rest day', () => {
    const resting = { ...water, rests: ['2026-12-03'] };
    assert.equal(dueReminders({ habits: [resting], counts: {} }, at(10, 15)).length, 0);
    assert.equal(dueReminders({ habits: [{ ...water, rests: ['2026-12-02'] }], counts: {} }, at(10, 15)).length, 1);
});

test('a repeating reminder comes at each of its times, once each, until done', () => {
    const every2 = { ...water, reminder: '09:00', repeatHours: 2, repeatUntil: '21:00' };
    assert.deepEqual(reminderTimes(9 * 60, 2, 21 * 60).map(m => m / 60), [9, 11, 13, 15, 17, 19, 21]);
    const data = { habits: [every2], counts: {} };
    assert.equal(dueReminders(data, at(9, 5))[0].key, '2026-12-03');
    const [eleven] = dueReminders(data, at(11, 10), { w: '2026-12-03' });
    assert.equal(eleven.key, '2026-12-03@11:00');
    assert.equal(dueReminders(data, at(11, 40), { w: '2026-12-03@11:00' }).length, 0);   // sent already
    assert.equal(dueReminders(data, at(13, 0), { w: '2026-12-03@11:00' }).length, 1);
    assert.equal(dueReminders(data, at(21, 10), { w: '2026-12-03@19:00' }).length, 1);   // the last one
    assert.equal(dueReminders(data, at(22, 40), { w: '2026-12-03@21:00' }).length, 0);   // none after it
    assert.equal(dueReminders({ habits: [every2], counts: { '2026-12-03': { w: 8 } } }, at(13, 0)).length, 0);
});

test('a missed repeat is skipped once the next one is close', () => {
    const every1 = { ...water, reminder: '09:00', repeatHours: 1, repeatUntil: '12:00' };
    assert.equal(dueReminders({ habits: [every1], counts: {} }, at(9, 59)).length, 1);
    assert.equal(dueReminders({ habits: [every1], counts: {} }, at(10, 0))[0].key, '2026-12-03@10:00');
});

test('a late evening reminder still comes when the job runs after midnight, once', () => {
    const late = { ...water, reminder: '23:50' };
    const midnight = { date: '2026-12-04', weekday: 5, minutes: 1 };
    const [due] = dueReminders({ habits: [late], counts: {} }, midnight);
    assert.equal(due.key, '2026-12-03');
    assert.equal(dueReminders({ habits: [late], counts: {} }, midnight, { w: '2026-12-03' }).length, 0);
    assert.equal(dueReminders({ habits: [late], counts: { '2026-12-03': { w: 8 } } }, midnight).length, 0);
    assert.equal(dueReminders({ habits: [late], counts: {} }, { ...midnight, minutes: 81 }).length, 0);   // too late
    const early = { ...water, reminder: '00:05', repeatHours: 0 };
    assert.equal(dueReminders({ habits: [early], counts: {} }, { ...midnight, minutes: 6 })[0].key, '2026-12-04');
});
