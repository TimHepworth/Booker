// The editor's advanced parts (Phase 6), shown under the form for an existing appointment: the recurring series and
// the dates it could not book, the attendees of a session with attendance and packages, its waiting list, and linked
// appointments. The server decides what applies (each part is empty when the configuration does not use it); every
// change is a small POST that goes through the booking engine, after which the editor reloads.
import { getJson, postForm } from '../http.js';
import { i18n } from '../i18n.js';

function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) {
        node.className = className;
    }
    if (text !== undefined && text !== null) {
        node.textContent = text;
    }
    return node;
}

function button(label, className, onClick) {
    const node = el('button', `btn btn-sm ${className}`, label);
    node.type = 'button';
    node.addEventListener('click', onClick);
    return node;
}

function addDays(isoDate, days) {
    const date = new Date(`${isoDate}T12:00:00Z`);
    date.setUTCDate(date.getUTCDate() + days);
    return date.toISOString().slice(0, 10);
}

export function createExtras({ config, root, context, onChanged, onReload, onOpen, onFollowUp }) {
    let appointment = null;
    let request = 0;
    let searchTimer = null;
    let uid = 0;
    const status = el('div', 'alert alert-danger small py-2 mb-2');
    status.setAttribute('role', 'alert');
    status.tabIndex = -1;

    function clear() {
        request++;
        appointment = null;
        root.hidden = true;
        root.replaceChildren();
    }

    function fail(message) {
        status.textContent = message ?? i18n.t('Diary.SaveFailed');
        status.hidden = false;
        root.prepend(status);
        status.focus();
    }

    async function run(url, data) {
        const result = await postForm(url, data ?? {});
        if (!result.ok) {
            fail(result.data?.message);
            return false;
        }
        onChanged(result.data?.message);
        onReload();
        return true;
    }

    function section(title) {
        const box = el('section', 'kb-extras-section mb-4');
        const id = `kb-extras-${++uid}`;
        const heading = el('h3', 'h6 mb-2', title);
        heading.id = id;
        box.setAttribute('aria-labelledby', id);
        box.append(heading);
        root.append(box);
        return box;
    }

    function renderSeries(series) {
        const box = section(i18n.t('Diary.Extras.Series'));
        box.append(el('p', 'small mb-2', series.summary));
        if (series.conflicts.length === 0) {
            return;
        }
        box.append(el('p', 'small text-body-secondary mb-1', i18n.t('Diary.Extras.Conflicts')));
        const list = el('ul', 'list-group list-group-flush kb-extras-list');
        for (const conflict of series.conflicts) {
            const item = el('li', 'list-group-item px-0');
            item.append(el('div', 'fw-semibold small', conflict.dateLabel), el('div', 'small text-body-secondary mb-1', conflict.reason));
            if (config.canEdit) {
                const actions = el('div', 'd-flex flex-wrap gap-2 align-items-center');
                const time = el('input', 'form-control form-control-sm kb-extras-time');
                time.type = 'time';
                time.value = appointment.time;
                time.step = String(config.slotMinutes * 60);
                time.setAttribute('aria-label', i18n.t('Diary.Extras.BookAtTime', conflict.dateLabel));
                const { locationId } = context();
                actions.append(
                    time,
                    button(i18n.t('Diary.Extras.BookAt'), 'btn-outline-primary', () => run(`/app/diary/series/${series.ruleId}/book`, {
                        date: conflict.date, time: time.value, location: locationId ?? undefined,
                    })),
                    button(i18n.t('Diary.Extras.Skip'), 'btn-outline-secondary', () => run(`/app/diary/series/${series.ruleId}/skip`, { date: conflict.date })),
                );
                item.append(actions);
            }
            list.append(item);
        }
        box.append(list);
    }

    function renderAttendees(data) {
        const box = section(i18n.t('Diary.Extras.Attendees'));
        if (data.capacity > 1) {
            box.append(el('p', 'small mb-2', i18n.t('Diary.Extras.PlacesTaken', data.placesTaken, data.capacity)));
        }
        const list = el('ul', 'list-group list-group-flush kb-extras-list');
        for (const attendee of data.attendees) {
            const item = el('li', 'list-group-item px-0');
            const name = attendee.places > 1 ? `${attendee.name} (${i18n.t('Diary.Places', attendee.places)})` : attendee.name;
            item.append(el('div', 'fw-semibold small', name));
            if (attendee.package) {
                item.append(el('div', 'small text-body-secondary', attendee.package));
            }
            const actions = el('div', 'd-flex flex-wrap gap-2 align-items-center mt-1');
            if (config.attendanceStatuses.length > 0) {
                const select = el('select', 'form-select form-select-sm w-auto');
                select.setAttribute('aria-label', i18n.t('Diary.Extras.Attendance', attendee.name));
                select.append(new Option(i18n.t('Diary.Extras.NotRecorded'), ''));
                for (const option of config.attendanceStatuses) {
                    select.append(new Option(option.label, option.code));
                }
                select.value = attendee.attendance ?? '';
                select.disabled = !config.canEdit;
                select.addEventListener('change', () => run(`/app/diary/attendees/${attendee.id}/attendance`, { status: select.value }));
                actions.append(select);
            }
            if (config.canEdit && attendee.packages.length > 0) {
                const select = el('select', 'form-select form-select-sm w-auto');
                select.setAttribute('aria-label', i18n.t('Diary.Extras.UsePackage', attendee.name));
                select.append(new Option(i18n.t('Diary.Extras.UsePackagePrompt'), ''));
                for (const option of attendee.packages) {
                    select.append(new Option(option.label, String(option.id)));
                }
                select.addEventListener('change', () => {
                    if (select.value) {
                        run(`/app/diary/attendees/${attendee.id}/package`, { customerPackageId: select.value });
                    }
                });
                actions.append(select);
            }
            if (data.canAddAttendees && data.attendees.length > 1) {
                const remove = button(i18n.t('Diary.Extras.Remove'), 'btn-outline-danger', () => run(`/app/diary/attendees/${attendee.id}/remove`));
                remove.setAttribute('aria-label', i18n.t('Diary.Extras.RemoveName', attendee.name));
                actions.append(remove);
            }
            if (actions.childElementCount > 0) {
                item.append(actions);
            }
            list.append(item);
        }
        box.append(list);
        if (data.canAddAttendees) {
            box.append(renderAdd(data));
        }
    }

    // Search for a customer, then add them to the session or, when it is full, to its waiting list.
    function renderAdd(data) {
        const wrap = el('div', 'mt-2');
        const id = `kb-extras-add-${++uid}`;
        const label = el('label', 'form-label small mb-1', i18n.t('Diary.Extras.AddAttendee'));
        label.htmlFor = id;
        const input = el('input', 'form-control form-control-sm');
        input.type = 'search';
        input.id = id;
        input.autocomplete = 'off';
        input.placeholder = i18n.t('Diary.Extras.SearchCustomer');
        const found = el('ul', 'list-group mt-1 kb-customer-results');
        found.setAttribute('aria-live', 'polite');
        const full = data.placesTaken >= data.capacity;
        input.addEventListener('input', () => {
            window.clearTimeout(searchTimer);
            searchTimer = window.setTimeout(async () => {
                const term = input.value.trim();
                found.replaceChildren();
                if (term.length < 2) {
                    return;
                }
                const result = await getJson(`/app/diary/customers?q=${encodeURIComponent(term)}`);
                if (!result.ok) {
                    return;
                }
                if (result.data.length === 0) {
                    found.append(el('li', 'list-group-item small text-body-secondary', i18n.t('Diary.Editor.NoMatches')));
                }
                for (const customer of result.data) {
                    const item = el('li', 'list-group-item d-flex flex-wrap gap-2 align-items-center');
                    item.append(el('span', 'small me-auto', customer.detail ? `${customer.name} · ${customer.detail}` : customer.name));
                    if (!full) {
                        item.append(button(i18n.t('Diary.Extras.Add'), 'btn-primary', () => run(`/app/diary/appointments/${appointment.id}/attendees`, { customerId: customer.id })));
                    }
                    if (config.waitingList) {
                        item.append(button(i18n.t('Diary.Extras.AddWaiting'), 'btn-outline-secondary', () => run(`/app/diary/appointments/${appointment.id}/waiting-list`, { customerId: customer.id })));
                    }
                    found.append(item);
                }
            }, 250);
        });
        wrap.append(label, input, found);
        if (full) {
            wrap.append(el('div', 'form-text', i18n.t(config.waitingList ? 'Diary.Extras.FullWaiting' : 'Diary.Extras.Full')));
        }
        return wrap;
    }

    function renderWaiting(entries) {
        const box = section(i18n.t('Diary.Extras.WaitingList'));
        if (entries.length === 0) {
            box.append(el('p', 'small text-body-secondary mb-0', i18n.t('Diary.Extras.NoneWaiting')));
            return;
        }
        const list = el('ol', 'list-group list-group-flush list-group-numbered kb-extras-list');
        for (const entry of entries) {
            const item = el('li', 'list-group-item px-0');
            const name = entry.places > 1 ? `${entry.name} (${i18n.t('Diary.Places', entry.places)})` : entry.name;
            item.append(el('span', 'fw-semibold small', name), el('span', 'badge text-bg-secondary ms-2', entry.statusLabel));
            if (entry.detail) {
                item.append(el('div', 'small text-body-secondary', entry.detail));
            }
            if (config.canEdit) {
                const actions = el('div', 'd-flex flex-wrap gap-2 mt-1');
                const act = (action) => () => run(`/app/diary/waiting-list/${entry.id}/${action}`);
                if (entry.status === 'Waiting') {
                    actions.append(button(i18n.t('Diary.Extras.Offer'), 'btn-outline-primary', act('offer')));
                }
                if (entry.status === 'Offered') {
                    actions.append(button(i18n.t('Diary.Extras.Accept'), 'btn-primary', act('accept')), button(i18n.t('Diary.Extras.Decline'), 'btn-outline-secondary', act('decline')));
                }
                actions.append(button(i18n.t('Diary.Extras.Remove'), 'btn-outline-danger', act('remove')));
                item.append(actions);
            }
            list.append(item);
        }
        box.append(list);
    }

    function renderLinks(links) {
        const box = section(i18n.t('Diary.Extras.Links'));
        if (links.length > 0) {
            const list = el('ul', 'list-group list-group-flush kb-extras-list');
            for (const link of links) {
                const item = el('li', 'list-group-item px-0');
                const text = link.isFollowing
                    ? i18n.t('Diary.Extras.LinkTo', link.kindLabel, link.when, link.statusLabel)
                    : i18n.t('Diary.Extras.LinkFrom', link.kindLabel, link.when, link.statusLabel);
                const open = el('button', 'btn btn-link btn-sm p-0 text-start', text);
                open.type = 'button';
                open.addEventListener('click', () => onOpen(link.otherId));
                item.append(open);
                list.append(item);
            }
            box.append(list);
        }
        const isOpen = !config.statuses.find((s) => s.code === appointment.status)?.isCancellation;
        if (config.canEdit && isOpen && appointment.customerId) {
            const actions = el('div', 'd-flex flex-wrap gap-2 mt-2');
            for (const kind of config.linkKinds) {
                const days = kind.code === 'FollowUp' ? (config.followUpDays ?? 0) : 0;
                actions.append(button(i18n.t('Diary.Extras.BookLinked', kind.label), 'btn-outline-primary', () => onFollowUp({
                    date: addDays(appointment.date, days),
                    time: appointment.time,
                    columnKind: null,
                    columnId: null,
                    customer: { id: appointment.customerId, name: appointment.customerName },
                    serviceIds: appointment.serviceIds,
                    link: { fromId: appointment.id, kind: kind.code, label: i18n.t('Diary.Extras.Linking', kind.label, appointment.reference) },
                })));
            }
            box.append(actions);
        }
    }

    async function load(a) {
        clear();
        appointment = a;
        const mine = request;
        const { locationId } = context();
        const result = await getJson(`/app/diary/appointments/${a.id}/extras${locationId ? `?location=${locationId}` : ''}`);
        if (!result.ok || mine !== request) {
            return;
        }
        const data = result.data;
        if (data.series) {
            renderSeries(data.series);
        }
        if (data.attendees.length > 0) {
            renderAttendees(data);
        }
        if (config.waitingList && (data.capacity > 1 || data.waiting.length > 0)) {
            renderWaiting(data.waiting);
        }
        if (config.linkKinds.length > 0) {
            renderLinks(data.links);
        }
        root.hidden = root.childElementCount === 0;
    }

    return { load, clear };
}
