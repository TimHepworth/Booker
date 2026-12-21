// Pure diary layout maths (no DOM), shared by every view and unit-tested with Node (node --test).
// Dates are 'yyyy-MM-dd' strings and times are minutes after local midnight in the diary's time zone. The server
// sends local wall-clock times, so nothing here depends on the browser's own time zone.

const DAY = 1440;

/** '2030-06-03T09:30' → { date: '2030-06-03', minute: 570 }. */
export function parseLocal(value) {
    const [date, time = '00:00'] = value.split('T');
    const [h, m] = time.split(':').map(Number);
    return { date, minute: h * 60 + m };
}

/** 570 → '09:30'; 1440 → '24:00'. */
export function formatMinute(minute) {
    const h = Math.floor(minute / 60);
    const m = minute % 60;
    return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

function toUtcDate(date) {
    const [y, m, d] = date.split('-').map(Number);
    return new Date(Date.UTC(y, m - 1, d));
}

function fromUtcDate(value) {
    return value.toISOString().slice(0, 10);
}

export function addDays(date, days) {
    const value = toUtcDate(date);
    value.setUTCDate(value.getUTCDate() + days);
    return fromUtcDate(value);
}

/** Whole days from a to b. */
export function daysBetween(a, b) {
    return Math.round((toUtcDate(b) - toUtcDate(a)) / 86400000);
}

/** 0 = Sunday … 6 = Saturday. */
export function dayOfWeek(date) {
    return toUtcDate(date).getUTCDay();
}

export function startOfWeek(date, firstDayOfWeek = 1) {
    const back = (dayOfWeek(date) - firstDayOfWeek + 7) % 7;
    return addDays(date, -back);
}

export function startOfMonth(date) {
    return `${date.slice(0, 8)}01`;
}

/** Adds months, keeping the day where the month allows it (31 January + 1 month = 28/29 February). */
export function addMonths(date, months) {
    const [y, m, d] = date.split('-').map(Number);
    const target = new Date(Date.UTC(y, m - 1 + months, 1));
    const last = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
    target.setUTCDate(Math.min(d, last));
    return fromUtcDate(target);
}

/** The weeks (rows of 7 dates) a month view shows: whole weeks from the first to the last day of the month. */
export function monthGrid(date, firstDayOfWeek = 1) {
    const first = startOfMonth(date);
    const lastOfMonth = addDays(addMonths(first, 1), -1);
    const weeks = [];
    for (let start = startOfWeek(first, firstDayOfWeek); start <= lastOfMonth; start = addDays(start, 7)) {
        weeks.push(Array.from({ length: 7 }, (_, i) => addDays(start, i)));
    }
    return weeks;
}

/** The range a view loads: { start, days }. */
export function visibleRange(view, date, firstDayOfWeek = 1) {
    switch (view) {
        case 'Week':
            return { start: startOfWeek(date, firstDayOfWeek), days: 7 };
        case 'Month': {
            const weeks = monthGrid(date, firstDayOfWeek);
            return { start: weeks[0][0], days: weeks.length * 7 };
        }
        case 'Agenda':
            return { start: date, days: 7 };
        default:
            return { start: date, days: 1 };
    }
}

/** The date the previous/next button goes to. */
export function stepDate(view, date, direction) {
    switch (view) {
        case 'Week':
        case 'Agenda':
            return addDays(date, 7 * direction);
        case 'Month':
            return addMonths(date, direction);
        default:
            return addDays(date, direction);
    }
}

export function snap(minute, slot) {
    return Math.round(minute / slot) * slot;
}

export function clamp(value, min, max) {
    return Math.min(Math.max(value, min), max);
}

/** The visible hours of a time grid: the configured day, widened to whole hours that hold every item. */
export function visibleHours(dayStart, dayEnd, items = []) {
    let from = dayStart;
    let to = dayEnd;
    for (const item of items) {
        from = Math.min(from, item.start);
        to = Math.max(to, item.end);
    }
    from = clamp(Math.floor(from / 60) * 60, 0, DAY);
    to = clamp(Math.ceil(to / 60) * 60, 0, DAY);
    if (to <= from) {
        to = Math.min(DAY, from + 60);
    }
    return { from, to };
}

/** Pixel offset of a minute in a grid that starts at `from`. */
export function minuteToY(minute, from, pxPerMinute) {
    return (minute - from) * pxPerMinute;
}

/** Minute at a pixel offset, snapped to the slot and kept inside the grid. */
export function yToMinute(y, from, to, pxPerMinute, slot) {
    return clamp(snap(from + y / pxPerMinute, slot), from, to);
}

/**
 * The part of an appointment that falls on `date` (appointments can cross midnight), or null.
 * Returns { start, end, continuesBefore, continuesAfter } in minutes of that date.
 */
export function segmentOnDate(startLocal, endLocal, date) {
    const s = parseLocal(startLocal);
    const e = parseLocal(endLocal);
    const startOffset = daysBetween(date, s.date) * DAY + s.minute;
    const endOffset = daysBetween(date, e.date) * DAY + e.minute;
    if (endOffset <= 0 || startOffset >= DAY) {
        return null;
    }
    return {
        start: Math.max(0, startOffset),
        end: Math.min(DAY, endOffset),
        continuesBefore: startOffset < 0,
        continuesAfter: endOffset > DAY,
    };
}

/**
 * Side-by-side layout of overlapping items in one column. Items are { id, start, end } in minutes. Each item gets
 * { lane, lanes }: overlapping items share a cluster and each takes its own lane; lanes = lanes in its cluster.
 */
export function layoutLanes(items) {
    const sorted = [...items].sort((a, b) => a.start - b.start || b.end - a.end || String(a.id).localeCompare(String(b.id)));
    const result = new Map();
    let cluster = [];
    let laneEnds = [];
    let clusterEnd = -Infinity;

    const close = () => {
        for (const entry of cluster) {
            result.set(entry.id, { lane: entry.lane, lanes: laneEnds.length });
        }
        cluster = [];
        laneEnds = [];
    };

    for (const item of sorted) {
        if (item.start >= clusterEnd) {
            close();
            clusterEnd = -Infinity;
        }
        let lane = laneEnds.findIndex((end) => end <= item.start);
        if (lane === -1) {
            lane = laneEnds.length;
            laneEnds.push(item.end);
        } else {
            laneEnds[lane] = item.end;
        }
        cluster.push({ id: item.id, lane });
        clusterEnd = Math.max(clusterEnd, item.end);
    }
    close();
    return result;
}

/**
 * Where a dragged appointment lands. `original` is { date, start, duration } (minutes); the drag moved it by
 * `deltaMinutes` vertically and to `targetDate`. The start snaps to the slot; the result may cross midnight.
 */
export function dropTarget(original, deltaMinutes, targetDate, slot) {
    let minute = snap(original.start + deltaMinutes, slot);
    let date = targetDate ?? original.date;
    while (minute < 0) {
        minute += DAY;
        date = addDays(date, -1);
    }
    while (minute >= DAY) {
        minute -= DAY;
        date = addDays(date, 1);
    }
    return { date, minute, time: formatMinute(minute) };
}

/** New length after dragging the bottom edge: snapped, at least one slot. */
export function resizeDuration(duration, deltaMinutes, slot, maxMinutes = DAY) {
    return clamp(snap(duration + deltaMinutes, slot), slot, maxMinutes);
}

/** Blocks of shading for one column on one date, merged and clipped to the visible hours. */
export function shadeBlocks(shades, from, to) {
    const blocks = shades
        .map((s) => ({ start: Math.max(s.from, from), end: Math.min(s.to, to) }))
        .filter((s) => s.end > s.start)
        .sort((a, b) => a.start - b.start);
    const merged = [];
    for (const block of blocks) {
        const last = merged[merged.length - 1];
        if (last && block.start <= last.end) {
            last.end = Math.max(last.end, block.end);
        } else {
            merged.push({ ...block });
        }
    }
    return merged;
}

/** For the month view: up to `max` items for a day and how many more there are. */
export function truncate(items, max) {
    return items.length <= max ? { shown: items, more: 0 } : { shown: items.slice(0, max - 1), more: items.length - (max - 1) };
}
