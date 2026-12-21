// The generic appointment diary (spec §14, ARCHITECTURE §14). Every business uses this one module: the page's
// configuration decides the columns (staff, resources or one column), the slot size, the visible hours, the words
// and whether buffers show. Views: Day (with columns), Week, Month and Agenda. Moves and resizes are sent to the
// server, which re-checks them; a refused move puts the appointment back and shows the server's localised reason.
import { getJson, postForm } from '../http.js';
import { i18n } from '../i18n.js';
import { showToast } from '../toast.js';
import * as L from './layout.js';
import { createEditor } from './editor.js';

const PX_PER_MINUTE = 1.1;
const ALL_VIEWS = ['Day', 'Week', 'Month', 'Agenda'];
const DRAG_THRESHOLD = 4;
const LONG_PRESS_MS = 450;

export function initDiary(root) {
    const config = JSON.parse(document.getElementById('kb-diary-config').textContent);
    const el = (selector) => root.querySelector(selector);
    const all = (selector) => [...root.querySelectorAll(selector)];
    const body = el('[data-kb-diary-body]');
    const live = el('[data-kb-diary-live]');
    const params = new URLSearchParams(window.location.search);
    const mobile = window.matchMedia('(max-width: 767.98px)').matches;
    // Only the views the business's plan includes (the server also refuses a month of data without it).
    const VIEWS = ALL_VIEWS.filter((v) => (config.views ?? ALL_VIEWS).includes(v));

    const state = {
        view: VIEWS.includes(params.get('view')) ? params.get('view') : (mobile ? config.mobileView : config.defaultView),
        date: /^\d{4}-\d{2}-\d{2}$/.test(params.get('date') ?? '') ? params.get('date') : config.today,
        columnType: config.columnTypes.includes(params.get('columns')) ? params.get('columns') : config.columnType,
        locationId: params.get('location') ? Number(params.get('location')) : (config.locations[0]?.id ?? null),
        filters: { staff: '', resource: '', service: '', status: 'active' },
        feed: null,
        fetchedAt: 0,
        request: 0,
    };
    const tooltips = [];
    let nowTimer = null;

    const editor = createEditor({
        config,
        root: document.querySelector('[data-kb-diary-editor]'),
        context: () => ({ feed: state.feed, locationId: state.locationId }),
        onSaved: (message) => {
            if (message) {
                showToast(message);
            }
            load();
        },
    });

    // ------------------------------------------------------------ Data

    async function load() {
        const range = L.visibleRange(state.view, state.date, config.firstDayOfWeek);
        const query = new URLSearchParams({ start: range.start, days: String(range.days) });
        if (state.locationId) {
            query.set('location', String(state.locationId));
        }
        const request = ++state.request;
        body.setAttribute('aria-busy', 'true');
        const result = await getJson(`/app/diary/feed?${query}`);
        if (request !== state.request) {
            return; // A later navigation superseded this one.
        }
        body.removeAttribute('aria-busy');
        if (!result.ok) {
            showToast(result.data?.message ?? i18n.t('Diary.LoadFailed'));
            return;
        }
        state.feed = result.data;
        state.fetchedAt = Date.now();
        syncFilters();
        render();
    }

    function remember() {
        const query = new URLSearchParams({ view: state.view, date: state.date });
        if (state.columnType !== config.columnType) {
            query.set('columns', state.columnType);
        }
        if (state.locationId && config.locations.length > 1) {
            query.set('location', String(state.locationId));
        }
        window.history.replaceState(null, '', `${window.location.pathname}?${query}`);
    }

    // ------------------------------------------------------------ Helpers

    const staffName = (id) => state.feed?.staff.find((s) => s.id === id)?.name ?? '';
    const resourceName = (id) => state.feed?.resources.find((r) => r.id === id)?.name ?? '';

    function formatDate(date, options) {
        const [y, m, d] = date.split('-').map(Number);
        return i18n.formatDate(new Date(Date.UTC(y, m - 1, d, 12)), { timeZone: 'UTC', ...options });
    }

    function formatTime(minute) {
        const h = Math.floor(minute / 60) % 24;
        return i18n.formatDate(new Date(Date.UTC(2000, 0, 1, h, minute % 60)), { timeZone: 'UTC', hour: '2-digit', minute: '2-digit' });
    }

    function nowLocal() {
        if (!state.feed) {
            return null;
        }
        const now = L.parseLocal(state.feed.now);
        const minute = now.minute + Math.floor((Date.now() - state.fetchedAt) / 60000);
        return { date: L.addDays(now.date, Math.floor(minute / 1440)), minute: minute % 1440 };
    }

    function visible(appointment) {
        const f = state.filters;
        if (f.status === 'active' && (appointment.status === 'Cancelled')) {
            return false;
        }
        if (f.status && f.status !== 'active' && f.status !== 'all' && appointment.status !== f.status) {
            return false;
        }
        if (f.service && String(appointment.serviceId) !== f.service) {
            return false;
        }
        if (f.staff && !appointment.staff.some((s) => String(s.id) === f.staff)) {
            return false;
        }
        if (f.resource && !appointment.resources.some((r) => String(r.id) === f.resource)) {
            return false;
        }
        return true;
    }

    function describe(a) {
        const start = L.parseLocal(a.start);
        const end = L.parseLocal(a.end);
        const parts = [
            `${formatTime(start.minute)}–${formatTime(end.minute)}`,
            a.customer ?? a.title ?? i18n.t('Diary.NoCustomer'),
            a.service ? (a.serviceCount > 1 ? i18n.t('Diary.MoreServices', a.service, a.serviceCount - 1) : a.service) : null,
            a.staff.length ? [...new Set(a.staff.map((s) => staffName(s.id)))].join(', ') : null,
            a.resources.length ? [...new Set(a.resources.map((r) => resourceName(r.id)))].join(', ') : null,
            a.capacity > 1 ? i18n.t('Diary.Places', a.places, a.capacity) : null,
            a.repeats ? i18n.t('Diary.Repeats') : null,
            a.statusLabel,
            a.price,
        ];
        return parts.filter(Boolean).join(' · ');
    }

    function announce(message) {
        live.textContent = '';
        window.setTimeout(() => { live.textContent = message; }, 50);
    }

    function clearTooltips() {
        while (tooltips.length) {
            tooltips.pop().dispose();
        }
    }

    function tooltip(element, text) {
        if (window.bootstrap?.Tooltip && window.matchMedia('(hover: hover)').matches) {
            tooltips.push(new window.bootstrap.Tooltip(element, { title: text, trigger: 'hover focus', placement: 'auto', container: 'body' }));
        }
    }

    function node(tag, className, text) {
        const element = document.createElement(tag);
        if (className) {
            element.className = className;
        }
        if (text !== undefined && text !== null) {
            element.textContent = text;
        }
        return element;
    }

    // ------------------------------------------------------------ Rendering

    function render() {
        clearTooltips();
        window.clearInterval(nowTimer);
        body.replaceChildren();
        renderToolbar();
        if (!state.feed) {
            return;
        }
        body.dataset.kbView = state.view;
        switch (state.view) {
            case 'Month':
                renderMonth();
                break;
            case 'Agenda':
                renderAgenda();
                break;
            default:
                renderGrid();
        }
        remember();
    }

    function renderToolbar() {
        const range = L.visibleRange(state.view, state.date, config.firstDayOfWeek);
        const title = el('[data-kb-diary-title]');
        if (state.view === 'Month') {
            title.textContent = formatDate(state.date, { month: 'long', year: 'numeric' });
        } else if (range.days === 1) {
            title.textContent = formatDate(state.date, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
        } else {
            const last = L.addDays(range.start, range.days - 1);
            title.textContent = `${formatDate(range.start, { day: 'numeric', month: 'short' })} – ${formatDate(last, { day: 'numeric', month: 'short', year: 'numeric' })}`;
        }
        el('[data-kb-diary-date]').value = state.date;
        for (const button of all('[data-kb-diary-view]')) {
            const active = button.dataset.kbDiaryView === state.view;
            button.classList.toggle('active', active);
            button.setAttribute('aria-pressed', String(active));
        }
        for (const button of all('[data-kb-diary-columns]')) {
            const active = button.dataset.kbDiaryColumns === state.columnType;
            button.classList.toggle('active', active);
            button.setAttribute('aria-pressed', String(active));
            button.disabled = state.view !== 'Day';
        }
        const zone = el('[data-kb-diary-zone]');
        const browserZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
        if (state.feed && state.feed.timeZone !== browserZone) {
            zone.textContent = i18n.t('Diary.TimeZoneNote', state.feed.timeZone);
            zone.hidden = false;
        } else {
            zone.hidden = true;
        }
    }

    function syncFilters() {
        const fill = (select, items) => {
            if (!select) {
                return;
            }
            const current = select.value;
            const first = select.options[0];
            select.replaceChildren(first);
            for (const item of items) {
                const option = node('option', null, item.name);
                option.value = String(item.id);
                select.append(option);
            }
            select.value = items.some((i) => String(i.id) === current) ? current : '';
        };
        fill(el('[data-kb-diary-filter="staff"]'), state.feed.staff);
        fill(el('[data-kb-diary-filter="resource"]'), state.feed.resources);
        state.filters.staff = el('[data-kb-diary-filter="staff"]')?.value ?? '';
        state.filters.resource = el('[data-kb-diary-filter="resource"]')?.value ?? '';
    }

    /** The columns of the time grid: owners in day view, dates in week view. */
    function gridColumns() {
        const feed = state.feed;
        if (state.view === 'Week') {
            return Array.from({ length: 7 }, (_, i) => {
                const date = L.addDays(feed.start, i);
                return { key: date, date, kind: 'Date', id: null, label: formatDate(date, { weekday: 'short', day: 'numeric' }), colour: null };
            });
        }
        const date = state.date;
        if (state.columnType === 'Staff') {
            return feed.staff.filter((s) => !state.filters.staff || String(s.id) === state.filters.staff)
                .map((s) => ({ key: `s${s.id}`, date, kind: 'Staff', id: s.id, label: s.name, colour: s.colour }));
        }
        if (state.columnType === 'Resource') {
            return feed.resources.filter((r) => !state.filters.resource || String(r.id) === state.filters.resource)
                .map((r) => ({ key: `r${r.id}`, date, kind: 'Resource', id: r.id, label: r.name, colour: r.colour }));
        }
        const location = config.locations.find((l) => l.id === feed.locationId);
        return [{ key: 'all', date, kind: 'All', id: null, label: location?.name ?? config.terms.appointmentPlural, colour: null }];
    }

    /** The allocation that puts an appointment in a column (for buffers), or undefined when it is not in it. */
    function placement(appointment, column) {
        if (column.kind === 'Staff') {
            return appointment.staff.find((s) => s.id === column.id);
        }
        if (column.kind === 'Resource') {
            return appointment.resources.find((r) => r.id === column.id);
        }
        return appointment.staff[0] ?? appointment.resources[0] ?? { start: appointment.start, end: appointment.end, blockStart: appointment.start, blockEnd: appointment.end };
    }

    function shadesFor(column) {
        const feed = state.feed;
        const date = column.date;
        let kind = column.kind;
        let id = column.id;
        if (column.kind === 'Date' || column.kind === 'All') {
            if (state.filters.staff) {
                kind = 'Staff';
                id = Number(state.filters.staff);
            } else if (state.filters.resource) {
                kind = 'Resource';
                id = Number(state.filters.resource);
            } else {
                kind = 'Location';
                id = feed.locationId;
            }
        }
        return feed.unavailable.filter((s) => s.date === date && ((s.kind === kind && s.id === id) || (s.kind === 'Location' && s.id === feed.locationId)));
    }

    function renderGrid() {
        const feed = state.feed;
        const columns = gridColumns();
        if (columns.length === 0) {
            body.append(node('p', 'kb-diary-empty text-body-secondary', i18n.t('Diary.NoColumns', state.columnType === 'Resource' ? config.terms.resourcePlural : config.terms.staffPlural)));
            return;
        }

        // Work out what each column shows, then the hours that fit it all.
        const placed = columns.map((column) => {
            const items = [];
            for (const appointment of feed.appointments.filter(visible)) {
                const allocation = placement(appointment, column);
                if (!allocation) {
                    continue;
                }
                const segment = L.segmentOnDate(appointment.start, appointment.end, column.date);
                if (!segment) {
                    continue;
                }
                const block = L.segmentOnDate(allocation.blockStart ?? appointment.start, allocation.blockEnd ?? appointment.end, column.date) ?? segment;
                items.push({ id: appointment.id, appointment, start: segment.start, end: segment.end, segment, block });
            }
            return { column, items };
        });
        const hours = L.visibleHours(config.dayStartMinute, config.dayEndMinute, placed.flatMap((p) => p.items));
        const height = (hours.to - hours.from) * PX_PER_MINUTE;

        const grid = node('div', 'kb-diary-grid');
        grid.style.setProperty('--kb-diary-columns', String(columns.length));
        grid.setAttribute('role', 'grid');
        grid.setAttribute('aria-label', el('[data-kb-diary-title]').textContent);

        const head = node('div', 'kb-diary-head');
        head.setAttribute('role', 'row');
        head.append(node('div', 'kb-diary-corner'));
        const today = nowLocal();
        for (const column of columns) {
            const cell = node('div', 'kb-diary-colhead');
            cell.setAttribute('role', 'columnheader');
            if (column.kind === 'Date') {
                const button = node('button', 'btn btn-link kb-diary-daylink', column.label);
                button.type = 'button';
                button.dataset.kbDiaryGoto = column.date;
                if (today && column.date === today.date) {
                    button.setAttribute('aria-current', 'date');
                }
                cell.append(button);
            } else {
                if (column.colour) {
                    cell.append(node('span', `kb-dot kb-colour-${column.colour}`));
                }
                cell.append(node('span', 'text-truncate', column.label));
            }
            head.append(cell);
        }
        grid.append(head);

        const scroll = node('div', 'kb-diary-scroll');
        // Focusable so the day can be scrolled from the keyboard even when it has no appointments to tab to.
        scroll.tabIndex = 0;
        scroll.setAttribute('role', 'rowgroup');
        const rows = node('div', 'kb-diary-rows');
        rows.style.height = `${height}px`;
        rows.setAttribute('role', 'row');

        const gutter = node('div', 'kb-diary-gutter');
        gutter.setAttribute('aria-hidden', 'true');
        for (let minute = hours.from; minute < hours.to; minute += 60) {
            const label = node('div', 'kb-diary-hour', formatTime(minute));
            label.style.top = `${L.minuteToY(minute, hours.from, PX_PER_MINUTE)}px`;
            gutter.append(label);
        }
        rows.append(gutter);

        const slotHeight = config.slotMinutes * PX_PER_MINUTE;
        for (const { column, items } of placed) {
            const col = node('div', 'kb-diary-col');
            col.setAttribute('role', 'gridcell');
            col.setAttribute('aria-label', `${column.label}, ${formatDate(column.date, { weekday: 'long', day: 'numeric', month: 'long' })}`);
            col.style.setProperty('--kb-diary-slot', `${slotHeight}px`);
            col.style.setProperty('--kb-diary-hourpx', `${60 * PX_PER_MINUTE}px`);
            col.style.setProperty('--kb-diary-hour-offset', `${((60 - (hours.from % 60)) % 60) * PX_PER_MINUTE}px`);
            col.dataset.kbCol = column.key;
            col.dataset.kbDate = column.date;
            col.dataset.kbKind = column.kind;
            if (column.id !== null) {
                col.dataset.kbColId = String(column.id);
            }
            col.dataset.kbFrom = String(hours.from);
            col.dataset.kbTo = String(hours.to);

            for (const shade of L.shadeBlocks(shadesFor(column), hours.from, hours.to)) {
                const block = node('div', 'kb-diary-shade');
                block.style.top = `${L.minuteToY(shade.start, hours.from, PX_PER_MINUTE)}px`;
                block.style.height = `${(shade.end - shade.start) * PX_PER_MINUTE}px`;
                block.setAttribute('aria-hidden', 'true');
                col.append(block);
            }

            const lanes = L.layoutLanes(items.map((i) => ({ id: i.id, start: Math.min(i.start, i.block.start), end: Math.max(i.end, i.block.end) })));
            for (const item of items) {
                const lane = lanes.get(item.id) ?? { lane: 0, lanes: 1 };
                if (config.showBuffers) {
                    addBuffer(col, item.block.start, item.segment.start, hours.from, lane);
                    addBuffer(col, item.segment.end, item.block.end, hours.from, lane);
                }
                col.append(appointmentBlock(item, column, hours, lane));
            }

            if (today && column.date === today.date && today.minute >= hours.from && today.minute <= hours.to) {
                const line = node('div', 'kb-diary-now');
                line.dataset.kbNow = 'true';
                line.style.top = `${L.minuteToY(today.minute, hours.from, PX_PER_MINUTE)}px`;
                line.setAttribute('aria-hidden', 'true');
                col.append(line);
            }
            rows.append(col);
        }

        scroll.append(rows);
        grid.append(scroll);
        body.append(grid);

        // Start the scroll at the working day (or now, when today is on screen).
        const focusMinute = today && columns.some((c) => c.date === today.date) ? Math.max(hours.from, today.minute - 60) : config.dayStartMinute;
        scroll.scrollTop = Math.max(0, L.minuteToY(focusMinute, hours.from, PX_PER_MINUTE) - 8);

        nowTimer = window.setInterval(() => {
            const now = nowLocal();
            for (const line of body.querySelectorAll('[data-kb-now]')) {
                line.style.top = `${L.minuteToY(now.minute, hours.from, PX_PER_MINUTE)}px`;
            }
        }, 60000);
    }

    function addBuffer(col, start, end, from, lane) {
        if (end <= start) {
            return;
        }
        const buffer = node('div', 'kb-diary-buffer');
        buffer.style.top = `${L.minuteToY(start, from, PX_PER_MINUTE)}px`;
        buffer.style.height = `${(end - start) * PX_PER_MINUTE}px`;
        buffer.style.left = `calc(${(lane.lane / lane.lanes) * 100}% + 2px)`;
        buffer.style.width = `calc(${100 / lane.lanes}% - 4px)`;
        buffer.setAttribute('aria-hidden', 'true');
        col.append(buffer);
    }

    function appointmentBlock(item, column, hours, lane) {
        const a = item.appointment;
        const block = node('div', `kb-appt kb-colour-${a.colour} kb-status-${a.status}`);
        block.dataset.kbAppt = String(a.id);
        block.tabIndex = 0;
        block.setAttribute('role', 'button');
        const text = describe(a);
        block.setAttribute('aria-label', text);
        block.style.top = `${L.minuteToY(item.start, hours.from, PX_PER_MINUTE)}px`;
        block.style.height = `${Math.max(18, (item.end - item.start) * PX_PER_MINUTE - 2)}px`;
        block.style.left = `calc(${(lane.lane / lane.lanes) * 100}% + 2px)`;
        block.style.width = `calc(${100 / lane.lanes}% - 4px)`;
        if (item.segment.continuesBefore) {
            block.classList.add('kb-appt-continues-before');
        }
        if (item.segment.continuesAfter) {
            block.classList.add('kb-appt-continues-after');
        }

        const start = L.parseLocal(a.start);
        const end = L.parseLocal(a.end);
        const time = node('span', 'kb-appt-time', `${formatTime(start.minute)}–${formatTime(end.minute)}`);
        if (a.repeats) {
            const icon = node('i', 'bi bi-arrow-repeat ms-1 kb-appt-repeat');
            icon.setAttribute('aria-hidden', 'true');
            time.append(icon);
        }
        block.append(time);
        block.append(node('span', 'kb-appt-title', a.capacity > 1 ? (a.service ?? a.title ?? '') : (a.customer ?? a.title ?? i18n.t('Diary.NoCustomer'))));
        if (a.capacity > 1) {
            block.append(node('span', 'kb-appt-meta', i18n.t('Diary.Places', a.places, a.capacity)));
        } else if (a.service) {
            block.append(node('span', 'kb-appt-meta', a.service));
        }
        if (a.status !== 'Confirmed') {
            block.append(node('span', 'kb-appt-status', a.statusLabel));
        }
        tooltip(block, text);

        const movable = config.canEdit && !['Cancelled', 'Completed', 'NoShow'].includes(a.status) && !item.segment.continuesBefore;
        if (movable) {
            block.classList.add('kb-appt-movable');
            if (!item.segment.continuesAfter) {
                const handle = node('span', 'kb-appt-resize');
                handle.setAttribute('aria-hidden', 'true');
                block.append(handle);
            }
            block.addEventListener('pointerdown', (event) => startDrag(event, block, item, column));
        }
        block.addEventListener('click', (event) => {
            if (block.dataset.kbSuppressClick) {
                delete block.dataset.kbSuppressClick;
                event.preventDefault();
                return;
            }
            editor.openExisting(a.id);
        });
        block.addEventListener('keydown', (event) => onBlockKey(event, item, column, movable));
        return block;
    }

    function renderMonth() {
        const feed = state.feed;
        const weeks = L.monthGrid(state.date, config.firstDayOfWeek);
        const month = state.date.slice(0, 7);
        const today = nowLocal();
        const table = node('table', 'table kb-diary-month mb-0');
        table.setAttribute('aria-label', el('[data-kb-diary-title]').textContent);
        const head = node('thead');
        const headRow = node('tr');
        for (const date of weeks[0]) {
            const th = node('th', null, formatDate(date, { weekday: 'short' }));
            th.scope = 'col';
            headRow.append(th);
        }
        head.append(headRow);
        table.append(head);
        const tbody = node('tbody');
        const byDate = new Map();
        for (const appointment of feed.appointments.filter(visible)) {
            const date = L.parseLocal(appointment.start).date;
            if (!byDate.has(date)) {
                byDate.set(date, []);
            }
            byDate.get(date).push(appointment);
        }
        for (const week of weeks) {
            const row = node('tr');
            for (const date of week) {
                const cell = node('td', date.startsWith(month) ? 'kb-month-day' : 'kb-month-day kb-month-outside');
                const day = node('button', 'btn btn-link kb-month-date', String(Number(date.slice(8))));
                day.type = 'button';
                day.dataset.kbDiaryGoto = date;
                day.setAttribute('aria-label', formatDate(date, { weekday: 'long', day: 'numeric', month: 'long' }));
                if (today && date === today.date) {
                    day.setAttribute('aria-current', 'date');
                }
                cell.append(day);
                const { shown, more } = L.truncate(byDate.get(date) ?? [], 4);
                const list = node('ul', 'list-unstyled mb-0');
                for (const appointment of shown) {
                    const li = node('li');
                    const chip = node('button', `kb-month-chip kb-colour-${appointment.colour} kb-status-${appointment.status}`);
                    chip.type = 'button';
                    chip.dataset.kbAppt = String(appointment.id);
                    chip.textContent = `${formatTime(L.parseLocal(appointment.start).minute)} ${appointment.customer ?? appointment.title ?? ''}`;
                    chip.setAttribute('aria-label', describe(appointment));
                    chip.addEventListener('click', () => editor.openExisting(appointment.id));
                    li.append(chip);
                    list.append(li);
                }
                if (more > 0) {
                    const li = node('li');
                    const link = node('button', 'btn btn-link btn-sm p-0 kb-month-more', i18n.t('Diary.More', more));
                    link.type = 'button';
                    link.dataset.kbDiaryGoto = date;
                    li.append(link);
                    list.append(li);
                }
                cell.append(list);
                row.append(cell);
            }
            tbody.append(row);
        }
        table.append(tbody);
        const wrapper = node('div', 'table-responsive');
        wrapper.append(table);
        body.append(wrapper);
    }

    function renderAgenda() {
        const feed = state.feed;
        const list = node('div', 'kb-agenda');
        let any = false;
        for (let i = 0; i < feed.days; i++) {
            const date = L.addDays(feed.start, i);
            const items = feed.appointments.filter(visible).filter((a) => L.parseLocal(a.start).date === date);
            if (items.length === 0) {
                continue;
            }
            any = true;
            const section = node('section', 'kb-agenda-day');
            section.append(node('h2', 'h6 kb-agenda-date', formatDate(date, { weekday: 'long', day: 'numeric', month: 'long' })));
            const ul = node('ul', 'list-group');
            for (const a of items) {
                const li = node('li', 'list-group-item p-0');
                const button = node('button', `kb-agenda-item kb-colour-${a.colour} kb-status-${a.status}`);
                button.type = 'button';
                button.dataset.kbAppt = String(a.id);
                const start = L.parseLocal(a.start);
                const end = L.parseLocal(a.end);
                button.append(node('span', 'kb-agenda-time', `${formatTime(start.minute)}–${formatTime(end.minute)}`));
                const main = node('span', 'kb-agenda-main');
                main.append(node('span', 'kb-agenda-title', a.customer ?? a.title ?? i18n.t('Diary.NoCustomer')));
                const who = [a.service, ...new Set(a.staff.map((s) => staffName(s.id))), ...new Set(a.resources.map((r) => resourceName(r.id)))].filter(Boolean).join(' · ');
                main.append(node('span', 'kb-agenda-meta', who));
                button.append(main);
                button.append(node('span', 'badge kb-status-badge', a.statusLabel));
                button.setAttribute('aria-label', describe(a));
                button.addEventListener('click', () => editor.openExisting(a.id));
                li.append(button);
                ul.append(li);
            }
            section.append(ul);
            list.append(section);
        }
        if (!any) {
            list.append(node('p', 'kb-diary-empty text-body-secondary', i18n.t('Diary.Empty', config.terms.appointmentPlural)));
        }
        body.append(list);
    }

    // ------------------------------------------------------------ Moving

    function sameKindColumn(target, column) {
        if (!target || target.dataset.kbKind !== column.kind) {
            return false;
        }
        return column.kind === 'Staff' || column.kind === 'Resource' || column.kind === 'Date' || target === column.element;
    }

    function startDrag(event, block, item, column) {
        if (event.button > 0) {
            return;
        }
        const resizing = Boolean(event.target.closest('.kb-appt-resize'));
        const origin = { x: event.clientX, y: event.clientY, top: block.offsetTop };
        const home = block.parentElement;
        const duration = L.parseLocal(item.appointment.end).minute - L.parseLocal(item.appointment.start).minute
            + L.daysBetween(L.parseLocal(item.appointment.start).date, L.parseLocal(item.appointment.end).date) * 1440;
        const drag = { armed: event.pointerType !== 'touch', moved: false, target: home, delta: 0, timer: null };

        if (event.pointerType === 'touch') {
            drag.timer = window.setTimeout(() => {
                drag.armed = true;
                block.classList.add('kb-appt-armed');
                navigator.vibrate?.(10);
            }, LONG_PRESS_MS);
        }

        const move = (e) => {
            const dx = e.clientX - origin.x;
            const dy = e.clientY - origin.y;
            if (!drag.armed) {
                if (Math.abs(dx) > 8 || Math.abs(dy) > 8) {
                    cleanup(); // A swipe: let the page scroll.
                }
                return;
            }
            if (!drag.moved && Math.abs(dx) < DRAG_THRESHOLD && Math.abs(dy) < DRAG_THRESHOLD) {
                return;
            }
            if (!drag.moved) {
                drag.moved = true;
                block.setPointerCapture?.(e.pointerId);
                block.classList.add('kb-appt-dragging');
                window.bootstrap?.Tooltip.getInstance(block)?.hide();
            }
            e.preventDefault();
            drag.delta = L.snap(dy / PX_PER_MINUTE, config.slotMinutes);
            if (resizing) {
                const length = L.resizeDuration(duration, drag.delta, config.slotMinutes);
                block.style.height = `${Math.max(18, length * PX_PER_MINUTE - 2)}px`;
                return;
            }
            const under = document.elementsFromPoint(e.clientX, e.clientY).find((x) => x.matches?.('[data-kb-col]'));
            if (under && under !== drag.target && sameKindColumn(under, { ...column, element: home })) {
                drag.target = under;
                under.append(block);
            }
            block.style.top = `${origin.top + drag.delta * PX_PER_MINUTE}px`;
            block.style.left = '2px';
            block.style.width = 'calc(100% - 4px)';
        };

        const up = () => {
            const moved = drag.moved;
            const target = drag.target;
            cleanup();
            if (!moved) {
                return;
            }
            block.dataset.kbSuppressClick = 'true';
            const start = L.parseLocal(item.appointment.start);
            if (resizing) {
                const length = L.resizeDuration(duration, drag.delta, config.slotMinutes);
                if (length === duration) {
                    render();
                    return;
                }
                commitMove(item.appointment, { date: start.date, time: L.formatMinute(start.minute), duration: length });
                return;
            }
            const targetDate = target.dataset.kbDate;
            const landing = L.dropTarget({ date: targetDate, start: start.minute }, drag.delta, targetDate, config.slotMinutes);
            const toColumn = target.dataset.kbColId ? Number(target.dataset.kbColId) : null;
            const changedColumn = (column.kind === 'Staff' || column.kind === 'Resource') && toColumn !== column.id;
            if (landing.date === start.date && landing.minute === start.minute && !changedColumn) {
                render();
                return;
            }
            commitMove(item.appointment, {
                date: landing.date,
                time: landing.time,
                columnKind: changedColumn ? column.kind : undefined,
                fromColumn: changedColumn ? column.id : undefined,
                toColumn: changedColumn ? toColumn : undefined,
            });
        };

        const cancel = () => {
            const moved = drag.moved;
            cleanup();
            if (moved) {
                render();
            }
        };

        function cleanup() {
            window.clearTimeout(drag.timer);
            drag.release?.();
            block.classList.remove('kb-appt-dragging', 'kb-appt-armed');
            window.removeEventListener('pointermove', move);
            window.removeEventListener('pointerup', up);
            window.removeEventListener('pointercancel', cancel);
            drag.armed = false;
        }

        // While a touch drag is armed, stop the page from scrolling under the finger.
        const holdScroll = (e) => {
            if (drag.armed) {
                e.preventDefault();
            }
        };
        block.addEventListener('touchmove', holdScroll, { passive: false });
        drag.release = () => block.removeEventListener('touchmove', holdScroll);
        window.addEventListener('pointermove', move, { passive: false });
        window.addEventListener('pointerup', up);
        window.addEventListener('pointercancel', cancel);
    }

    function onBlockKey(event, item, column, movable) {
        if (event.key === 'Enter' || event.key === ' ') {
            event.preventDefault();
            editor.openExisting(item.appointment.id);
            return;
        }
        if (!movable || !event.altKey || !['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(event.key)) {
            return;
        }
        event.preventDefault();
        const a = item.appointment;
        const start = L.parseLocal(a.start);
        const duration = L.parseLocal(a.end).minute - start.minute + L.daysBetween(start.date, L.parseLocal(a.end).date) * 1440;
        const step = event.key === 'ArrowUp' ? -config.slotMinutes : event.key === 'ArrowDown' ? config.slotMinutes : 0;
        if (event.shiftKey && step) {
            commitMove(a, { date: start.date, time: L.formatMinute(start.minute), duration: L.resizeDuration(duration, step, config.slotMinutes) }, a.id);
            return;
        }
        if (step) {
            const landing = L.dropTarget({ date: start.date, start: start.minute }, step, start.date, config.slotMinutes);
            commitMove(a, { date: landing.date, time: landing.time }, a.id);
            return;
        }
        const direction = event.key === 'ArrowLeft' ? -1 : 1;
        if (column.kind === 'Date') {
            commitMove(a, { date: L.addDays(start.date, direction), time: L.formatMinute(start.minute) }, a.id);
            return;
        }
        if (column.kind === 'Staff' || column.kind === 'Resource') {
            const columns = gridColumns();
            const index = columns.findIndex((c) => c.kind === column.kind && c.id === column.id);
            const next = columns[index + direction];
            if (next) {
                commitMove(a, { date: start.date, time: L.formatMinute(start.minute), columnKind: column.kind, fromColumn: column.id, toColumn: next.id }, a.id);
            }
        }
    }

    async function commitMove(appointment, change, refocusId) {
        const block = body.querySelector(`[data-kb-appt="${appointment.id}"]`);
        block?.classList.add('kb-appt-saving');
        const result = await postForm(`/app/diary/appointments/${appointment.id}/move`, {
            rowVersion: appointment.rowVersion,
            date: change.date,
            time: change.time,
            duration: change.duration,
            columnKind: change.columnKind,
            fromColumn: change.fromColumn,
            toColumn: change.toColumn,
            locationId: state.locationId ?? undefined,
        });
        if (result.ok) {
            // A successful move speaks for itself on screen; screen readers hear it.
            announce(result.data.message);
            await load();
        } else {
            // Put it back where it was, and say why.
            render();
            const message = result.data?.message ?? i18n.t('Diary.MoveFailed');
            announce(message);
            showToast(message);
            body.querySelector(`[data-kb-appt="${appointment.id}"]`)?.classList.add('kb-appt-refused');
        }
        if (refocusId) {
            body.querySelector(`[data-kb-appt="${refocusId}"]`)?.focus();
        }
    }

    // ------------------------------------------------------------ Creating

    body.addEventListener('click', (event) => {
        const goto = event.target.closest('[data-kb-diary-goto]');
        if (goto) {
            state.date = goto.dataset.kbDiaryGoto;
            state.view = 'Day';
            load();
            return;
        }
        if (!config.canEdit) {
            return;
        }
        const col = event.target.closest('[data-kb-col]');
        if (!col || event.target.closest('[data-kb-appt]')) {
            return;
        }
        const rect = col.getBoundingClientRect();
        const from = Number(col.dataset.kbFrom);
        const to = Number(col.dataset.kbTo);
        const minute = Math.min(L.yToMinute(event.clientY - rect.top, from, to, PX_PER_MINUTE, config.slotMinutes), to - config.slotMinutes);
        editor.openNew({
            date: col.dataset.kbDate,
            time: L.formatMinute(Math.floor(minute / config.slotMinutes) * config.slotMinutes),
            columnKind: col.dataset.kbKind,
            columnId: col.dataset.kbColId ? Number(col.dataset.kbColId) : null,
        });
    });

    // ------------------------------------------------------------ Toolbar

    root.addEventListener('click', (event) => {
        const nav = event.target.closest('[data-kb-diary-nav]');
        if (nav) {
            const action = nav.dataset.kbDiaryNav;
            state.date = action === 'today' ? nowLocal()?.date ?? config.today : L.stepDate(state.view, state.date, action === 'next' ? 1 : -1);
            load();
            return;
        }
        const view = event.target.closest('[data-kb-diary-view]');
        if (view) {
            state.view = view.dataset.kbDiaryView;
            load();
            return;
        }
        const columns = event.target.closest('[data-kb-diary-columns]');
        if (columns) {
            state.columnType = columns.dataset.kbDiaryColumns;
            render();
            return;
        }
        if (event.target.closest('[data-kb-diary-new]')) {
            editor.openNew({ date: state.date, time: L.formatMinute(L.snap(Math.max(config.dayStartMinute, nowLocal()?.minute ?? 0), config.slotMinutes)), columnKind: null, columnId: null });
        }
    });

    el('[data-kb-diary-date]').addEventListener('change', (event) => {
        if (event.target.value) {
            state.date = event.target.value;
            load();
        }
    });

    for (const select of all('[data-kb-diary-filter]')) {
        select.addEventListener('change', () => {
            const key = select.dataset.kbDiaryFilter;
            if (key === 'location') {
                state.locationId = select.value ? Number(select.value) : null;
                load();
                return;
            }
            state.filters[key] = select.value;
            render();
        });
    }

    i18n.ready.then(load);
    return { load, state };
}
