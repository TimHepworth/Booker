// Unit tests for the diary layout maths. Run with: node --test "tests/js/*.test.mjs"
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as L from '../../src/Booker.Web/wwwroot/js/modules/diary/layout.js';

test('parses and formats local wall-clock times', () => {
    assert.deepEqual(L.parseLocal('2030-06-03T09:30'), { date: '2030-06-03', minute: 570 });
    assert.equal(L.formatMinute(570), '09:30');
    assert.equal(L.formatMinute(0), '00:00');
    assert.equal(L.formatMinute(1440), '24:00');
});

test('date arithmetic ignores the browser time zone and DST', () => {
    assert.equal(L.addDays('2030-03-30', 1), '2030-03-31');
    assert.equal(L.addDays('2030-03-31', 1), '2030-04-01');
    assert.equal(L.addDays('2030-01-01', -1), '2029-12-31');
    assert.equal(L.daysBetween('2030-10-26', '2030-10-28'), 2);
    assert.equal(L.dayOfWeek('2030-06-03'), 1); // a Monday
});

test('weeks start on the culture’s first day', () => {
    assert.equal(L.startOfWeek('2030-06-05', 1), '2030-06-03');
    assert.equal(L.startOfWeek('2030-06-05', 0), '2030-06-02');
    assert.equal(L.startOfWeek('2030-06-03', 1), '2030-06-03');
});

test('months add without overflowing short months', () => {
    assert.equal(L.addMonths('2030-01-31', 1), '2030-02-28');
    assert.equal(L.addMonths('2032-01-31', 1), '2032-02-29');
    assert.equal(L.addMonths('2030-12-15', 1), '2031-01-15');
    assert.equal(L.addMonths('2030-03-31', -1), '2030-02-28');
});

test('the month grid covers whole weeks from the first to the last day', () => {
    const weeks = L.monthGrid('2030-06-17', 1);
    assert.equal(weeks[0][0], '2030-05-27');
    assert.equal(weeks.at(-1)[6], '2030-06-30'); // 30 June 2030 is a Sunday
    assert.ok(weeks.every((w) => w.length === 7));
    assert.ok(weeks.flat().includes('2030-06-30'));
    assert.equal(L.monthGrid('2030-02-10', 1).length, 5); // 1 February 2030 is a Friday
    assert.equal(L.monthGrid('2027-02-10', 1).length, 4); // February 2027 is exactly four Monday-to-Sunday weeks
});

test('visible ranges and navigation steps per view', () => {
    assert.deepEqual(L.visibleRange('Day', '2030-06-05', 1), { start: '2030-06-05', days: 1 });
    assert.deepEqual(L.visibleRange('Week', '2030-06-05', 1), { start: '2030-06-03', days: 7 });
    assert.deepEqual(L.visibleRange('Agenda', '2030-06-05', 1), { start: '2030-06-05', days: 7 });
    const month = L.visibleRange('Month', '2030-06-05', 1);
    assert.equal(month.start, '2030-05-27');
    assert.equal(month.days % 7, 0);
    assert.equal(L.stepDate('Day', '2030-06-05', 1), '2030-06-06');
    assert.equal(L.stepDate('Week', '2030-06-05', -1), '2030-05-29');
    assert.equal(L.stepDate('Month', '2030-01-31', 1), '2030-02-28');
});

test('pixels and minutes convert both ways, snapped to the slot', () => {
    assert.equal(L.minuteToY(600, 480, 1.1), 132);
    assert.equal(L.yToMinute(132, 480, 1200, 1.1, 15), 600);
    assert.equal(L.yToMinute(140, 480, 1200, 1.1, 15), 600);
    assert.equal(L.yToMinute(-50, 480, 1200, 1.1, 15), 480);
    assert.equal(L.yToMinute(99999, 480, 1200, 1.1, 15), 1200);
});

test('visible hours widen to whole hours to fit every appointment', () => {
    assert.deepEqual(L.visibleHours(480, 1200, []), { from: 480, to: 1200 });
    assert.deepEqual(L.visibleHours(480, 1200, [{ start: 450, end: 500 }, { start: 1190, end: 1230 }]), { from: 420, to: 1260 });
    assert.deepEqual(L.visibleHours(600, 1410, []), { from: 600, to: 1440 });
});

test('appointments crossing midnight are split across days', () => {
    const before = L.segmentOnDate('2030-06-03T22:00', '2030-06-04T02:00', '2030-06-03');
    assert.deepEqual(before, { start: 1320, end: 1440, continuesBefore: false, continuesAfter: true });
    const after = L.segmentOnDate('2030-06-03T22:00', '2030-06-04T02:00', '2030-06-04');
    assert.deepEqual(after, { start: 0, end: 120, continuesBefore: true, continuesAfter: false });
    assert.equal(L.segmentOnDate('2030-06-03T22:00', '2030-06-04T02:00', '2030-06-05'), null);
    assert.equal(L.segmentOnDate('2030-06-03T09:00', '2030-06-03T10:00', '2030-06-04'), null);
});

test('overlapping appointments share a column side by side', () => {
    const lanes = L.layoutLanes([
        { id: 1, start: 540, end: 600 },
        { id: 2, start: 570, end: 630 },
        { id: 3, start: 600, end: 660 },
        { id: 4, start: 700, end: 760 },
    ]);
    assert.deepEqual(lanes.get(1), { lane: 0, lanes: 2 });
    assert.deepEqual(lanes.get(2), { lane: 1, lanes: 2 });
    assert.deepEqual(lanes.get(3), { lane: 0, lanes: 2 });
    assert.deepEqual(lanes.get(4), { lane: 0, lanes: 1 });
});

test('three-way overlaps get three lanes; touching ones do not overlap', () => {
    const lanes = L.layoutLanes([
        { id: 'a', start: 0, end: 60 },
        { id: 'b', start: 0, end: 60 },
        { id: 'c', start: 30, end: 90 },
        { id: 'd', start: 90, end: 120 },
    ]);
    assert.equal(lanes.get('a').lanes, 3);
    assert.equal(new Set(['a', 'b', 'c'].map((k) => lanes.get(k).lane)).size, 3);
    assert.deepEqual(lanes.get('d'), { lane: 0, lanes: 1 });
});

test('a drop snaps to the slot and can cross midnight', () => {
    assert.deepEqual(L.dropTarget({ date: '2030-06-03', start: 600 }, 37, '2030-06-03', 15), { date: '2030-06-03', minute: 630, time: '10:30' });
    assert.deepEqual(L.dropTarget({ date: '2030-06-03', start: 600 }, -20, '2030-06-05', 15), { date: '2030-06-05', minute: 585, time: '09:45' });
    assert.deepEqual(L.dropTarget({ date: '2030-06-03', start: 1410 }, 60, '2030-06-03', 30), { date: '2030-06-04', minute: 30, time: '00:30' });
    assert.deepEqual(L.dropTarget({ date: '2030-06-03', start: 15 }, -30, '2030-06-03', 15), { date: '2030-06-02', minute: 1425, time: '23:45' });
});

test('a resize keeps at least one slot', () => {
    assert.equal(L.resizeDuration(60, 25, 15), 90);
    assert.equal(L.resizeDuration(60, -100, 15), 15);
    assert.equal(L.resizeDuration(60, 2000, 30), 1440);
});

test('shading merges, clips and sorts', () => {
    const blocks = L.shadeBlocks([{ from: 1020, to: 1440 }, { from: 0, to: 540 }, { from: 500, to: 560 }], 480, 1200);
    assert.deepEqual(blocks, [{ start: 480, end: 560 }, { start: 1020, end: 1200 }]);
    assert.deepEqual(L.shadeBlocks([{ from: 0, to: 300 }], 480, 1200), []);
});

test('month cells show a few entries and count the rest', () => {
    assert.deepEqual(L.truncate([1, 2, 3], 4), { shown: [1, 2, 3], more: 0 });
    assert.deepEqual(L.truncate([1, 2, 3, 4, 5, 6], 4), { shown: [1, 2, 3], more: 3 });
});
