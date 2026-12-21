// The appointment editor: a Bootstrap offcanvas with a server-rendered form. Which fields show depends on the
// configuration (staff, resources, locations, variable durations, the business's appointment fields). It is also
// the accessible alternative to dragging: date, time, length and column can all be changed here.
import { getJson, postForm } from '../http.js';
import { i18n } from '../i18n.js';
import { createExtras } from './extras.js';

export function createEditor({ config, root, context, onSaved }) {
    const form = root.querySelector('form');
    const field = (name) => form.elements.namedItem(name);
    const q = (selector) => root.querySelector(selector);
    const panel = window.bootstrap?.Offcanvas.getOrCreateInstance(root);
    const error = q('[data-kb-editor-error]');
    const results = q('[data-kb-customer-results]');
    const search = q('[data-kb-customer-search]');
    const chosen = q('[data-kb-customer-chosen]');
    const extraRows = [...root.querySelectorAll('[data-kb-extra-service]')];
    const extraAdd = q('[data-kb-extra-add]');
    const packageBox = q('[data-kb-package]');
    const repeatBox = q('[data-kb-repeat]');
    const scopeBox = q('[data-kb-scope]');
    const linking = q('[data-kb-editor-linking]');
    let current = null;
    let searchTimer = null;
    let packageRequest = 0;
    const extras = createExtras({
        config,
        root: q('[data-kb-editor-extras]'),
        context,
        onChanged: (message) => onSaved(message, { keepOpen: true }),
        onReload: () => current && openExisting(current.id),
        onOpen: (id) => openExisting(id),
        onFollowUp: (preset) => openNew(preset),
    });

    // Extra services: hidden, disabled rows are revealed one at a time, so only the chosen ones are posted.
    function setExtraServices(ids) {
        extraRows.forEach((row, index) => {
            const select = row.querySelector('select');
            const id = ids[index];
            row.hidden = id === undefined;
            select.disabled = id === undefined;
            if (id !== undefined) {
                select.value = String(id);
            }
        });
        if (extraAdd) {
            extraAdd.hidden = extraRows.every((row) => !row.hidden);
        }
    }

    for (const row of extraRows) {
        row.querySelector('[data-kb-extra-remove]').addEventListener('click', () => {
            const kept = extraRows.filter((r) => !r.hidden && r !== row).map((r) => r.querySelector('select').value);
            setExtraServices(kept);
            (extraAdd && !extraAdd.hidden ? extraAdd : field('ServiceId')).focus();
        });
    }

    extraAdd?.addEventListener('click', () => {
        const kept = extraRows.filter((r) => !r.hidden).map((r) => r.querySelector('select').value);
        setExtraServices([...kept, String(config.services[0]?.id ?? '')]);
        extraRows[kept.length]?.querySelector('select').focus();
    });

    // A prepaid package can pay for a new booking when the customer holds one for the chosen service.
    async function loadPackages() {
        if (!packageBox) {
            return;
        }
        const select = field('CustomerPackageId');
        const customerId = field('CustomerId').value;
        const serviceId = field('ServiceId').value;
        const request = ++packageRequest;
        select.replaceChildren(select.options[0]);
        packageBox.hidden = true;
        if (current || !customerId || !serviceId) {
            return;
        }
        const result = await getJson(`/app/diary/customers/${customerId}/packages?service=${serviceId}`);
        if (!result.ok || request !== packageRequest || result.data.length === 0) {
            return;
        }
        for (const item of result.data) {
            const option = document.createElement('option');
            option.value = String(item.id);
            option.textContent = item.label;
            select.append(option);
        }
        packageBox.hidden = false;
    }

    // Repeat: how often, and on which days for weekly patterns; the chosen date's weekday is ticked by default.
    function weekdayBit(isoDate) {
        const day = new Date(`${isoDate}T12:00:00Z`).getUTCDay();
        return 1 << ((day + 6) % 7);
    }

    function syncRepeat() {
        if (!repeatBox) {
            return;
        }
        const frequency = field('RepeatFrequency').value;
        for (const more of repeatBox.querySelectorAll('[data-kb-repeat-more]')) {
            more.hidden = !frequency;
        }
        const weekly = frequency === 'Weekly' || frequency === 'Fortnightly';
        const days = repeatBox.querySelector('[data-kb-repeat-weekdays]');
        days.hidden = !weekly;
        const boxes = [...days.querySelectorAll('input[type=checkbox]')];
        for (const box of boxes) {
            box.disabled = !weekly;
        }
        if (weekly && !boxes.some((box) => box.checked) && field('Date').value) {
            const bit = String(weekdayBit(field('Date').value));
            const box = boxes.find((b) => b.value === bit);
            if (box) {
                box.checked = true;
            }
        }
        const interval = field('RepeatInterval');
        interval.disabled = !frequency || frequency === 'Fortnightly';
        if (frequency === 'Fortnightly') {
            interval.value = '1';
        }
    }

    function fillOwners(select, items, anyLabel) {
        if (!select) {
            return;
        }
        select.replaceChildren();
        const any = document.createElement('option');
        any.value = '';
        any.textContent = anyLabel;
        select.append(any);
        for (const item of items) {
            const option = document.createElement('option');
            option.value = String(item.id);
            option.textContent = item.name;
            select.append(option);
        }
    }

    function prepare() {
        const { feed, locationId } = context();
        fillOwners(field('StaffId'), feed?.staff ?? [], i18n.t('Diary.Editor.Any', config.terms.staff));
        fillOwners(field('ResourceId'), feed?.resources ?? [], i18n.t('Diary.Editor.Any', config.terms.resource));
        form.reset();
        for (const control of form.elements) {
            control.disabled = false;
        }
        if (field('LocationId')) {
            field('LocationId').value = locationId ? String(locationId) : field('LocationId').value;
        }
        error.hidden = true;
        error.textContent = '';
        results.replaceChildren();
        q('[data-kb-editor-confirm]').hidden = true;
        setExtraServices([]);
        if (packageBox) {
            packageBox.hidden = true;
            field('CustomerPackageId').replaceChildren(field('CustomerPackageId').options[0]);
        }
        if (repeatBox) {
            repeatBox.hidden = true;
            field('RepeatFrequency').value = '';
            field('RepeatInterval').value = '1';
            syncRepeat();
        }
        scopeBox.hidden = true;
        form.querySelector('#kb-scope-this').checked = true;
        field('LinkFromId').value = '';
        field('LinkKind').value = '';
        linking.hidden = true;
        linking.textContent = '';
        extras.clear();
        for (const input of form.querySelectorAll('[data-kb-field] input, [data-kb-field] select, [data-kb-field] textarea')) {
            if (input.type === 'checkbox') {
                input.checked = false;
            } else if (input.type !== 'hidden') {
                input.value = '';
            }
        }
    }

    function setCustomer(id, name) {
        field('CustomerId').value = id ? String(id) : '';
        chosen.textContent = name ?? '';
        chosen.hidden = !name;
        search.value = '';
        results.replaceChildren();
        loadPackages();
    }

    function setStatusOptions(status, next) {
        const select = field('Status');
        select.replaceChildren();
        for (const code of [status, ...next]) {
            const option = document.createElement('option');
            option.value = code;
            option.textContent = config.statuses.find((s) => s.code === code)?.label ?? code;
            select.append(option);
        }
        select.value = status;
    }

    function openNew({ date, time, columnKind, columnId, customer, serviceIds, link }) {
        current = null;
        prepare();
        q('[data-kb-editor-title]').textContent = i18n.t('Diary.Editor.New', config.terms.appointment);
        q('[data-kb-editor-existing]').hidden = true;
        q('[data-kb-editor-status]').hidden = true;
        q('[data-kb-editor-cancel]').hidden = true;
        setCustomer(customer?.id ?? null, customer?.name ?? null);
        field('RowVersion').value = '';
        field('Date').value = date;
        field('Time').value = time;
        if (serviceIds?.length) {
            field('ServiceId').value = String(serviceIds[0]);
            setExtraServices(serviceIds.slice(1, extraRows.length + 1));
        } else if (config.services.length === 1) {
            field('ServiceId').value = String(config.services[0].id);
        }
        if (repeatBox) {
            repeatBox.hidden = false;
            syncRepeat();
        }
        if (link) {
            field('LinkFromId').value = String(link.fromId);
            field('LinkKind').value = link.kind;
            linking.textContent = link.label;
            linking.hidden = false;
        }
        loadPackages();
        if (columnKind === 'Staff' && field('StaffId')) {
            field('StaffId').value = String(columnId);
        }
        if (columnKind === 'Resource' && field('ResourceId')) {
            field('ResourceId').value = String(columnId);
        }
        if (field('Duration')) {
            const service = config.services.find((s) => String(s.id) === field('ServiceId').value);
            field('Duration').value = String(service?.durationMinutes ?? config.defaultDurationMinutes);
        }
        panel.show();
    }

    async function openExisting(id) {
        const { locationId } = context();
        const result = await getJson(`/app/diary/appointments/${id}${locationId ? `?location=${locationId}` : ''}`);
        if (!result.ok) {
            return;
        }
        const a = result.data;
        current = a;
        prepare();
        q('[data-kb-editor-title]').textContent = i18n.t('Diary.Editor.Edit', config.terms.appointment, a.reference);
        q('[data-kb-editor-existing]').hidden = false;
        q('[data-kb-editor-reference]').textContent = a.reference;
        q('[data-kb-editor-price]').textContent = [a.price, a.deposit ? i18n.t('Diary.Editor.Deposit', a.deposit) : null].filter(Boolean).join(' · ') || '–';
        setCustomer(a.customerId, a.customerName);
        field('RowVersion').value = a.rowVersion;
        field('Date').value = a.date;
        field('Time').value = a.time;
        field('ServiceId').value = a.serviceId ? String(a.serviceId) : '';
        setExtraServices((a.serviceIds ?? []).slice(1, extraRows.length + 1));
        scopeBox.hidden = !a.inSeries || !config.canEdit;
        if (field('StaffId')) {
            field('StaffId').value = a.staffId ? String(a.staffId) : '';
        }
        if (field('ResourceId')) {
            field('ResourceId').value = a.resourceId ? String(a.resourceId) : '';
        }
        if (field('LocationId') && a.locationId) {
            field('LocationId').value = String(a.locationId);
        }
        if (field('Duration')) {
            field('Duration').value = String(a.duration);
        }
        field('Notes').value = a.notes ?? '';
        for (const [key, value] of Object.entries(a.fields ?? {})) {
            const input = form.querySelector(`[name="Fields[${CSS.escape(key)}]"]:not([type=hidden])`);
            if (!input) {
                continue;
            }
            if (input.type === 'checkbox') {
                input.checked = value === 'true';
            } else {
                input.value = value ?? '';
            }
        }
        q('[data-kb-editor-status]').hidden = false;
        setStatusOptions(a.status, a.nextStatuses.filter((s) => s !== 'Cancelled'));
        q('[data-kb-editor-cancel]').hidden = !config.canEdit || !a.nextStatuses.includes('Cancelled');
        const readOnly = !config.canEdit || config.statuses.find((s) => s.code === a.status)?.isTerminal;
        for (const control of form.elements) {
            if (control.type !== 'hidden' && !control.matches('[data-kb-editor-close]')) {
                control.disabled = Boolean(readOnly);
            }
        }
        setExtraServices((a.serviceIds ?? []).slice(1, extraRows.length + 1));
        if (readOnly) {
            for (const row of extraRows) {
                row.querySelector('select').disabled = true;
                row.querySelector('[data-kb-extra-remove]').disabled = true;
            }
            if (extraAdd) {
                extraAdd.disabled = true;
            }
        }
        panel.show();
        extras.load(a);
    }

    function showError(message) {
        error.textContent = message;
        error.hidden = false;
        error.focus();
    }

    form.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!form.reportValidity()) {
            return;
        }
        if (!field('CustomerId').value) {
            showError(i18n.t('Diary.Editor.ChooseCustomer', config.terms.customer));
            search.focus();
            return;
        }
        const data = new FormData(form);
        const url = current ? `/app/diary/appointments/${current.id}` : '/app/diary/appointments';
        const submit = form.querySelector('[type=submit]');
        submit.disabled = true;
        const result = await postForm(url, data);
        submit.disabled = false;
        if (!result.ok) {
            showError(result.data?.message ?? i18n.t('Diary.SaveFailed'));
            return;
        }
        panel.hide();
        onSaved(result.data.message);
    });

    q('[data-kb-editor-cancel]').addEventListener('click', () => {
        q('[data-kb-editor-confirm]').hidden = false;
        q('[data-kb-editor-confirm] [data-kb-editor-confirm-yes]').focus();
    });

    q('[data-kb-editor-confirm-no]').addEventListener('click', () => {
        q('[data-kb-editor-confirm]').hidden = true;
        q('[data-kb-editor-cancel]').focus();
    });

    q('[data-kb-editor-confirm-yes]').addEventListener('click', async () => {
        const result = await postForm(`/app/diary/appointments/${current.id}/status`, {
            status: 'Cancelled',
            rowVersion: field('RowVersion').value,
            scope: current.inSeries && form.querySelector('#kb-scope-following')?.checked ? 'following' : 'this',
        });
        if (!result.ok) {
            showError(result.data?.message ?? i18n.t('Diary.SaveFailed'));
            return;
        }
        panel.hide();
        onSaved(result.data.message);
    });

    field('ServiceId').addEventListener('change', () => {
        const service = config.services.find((s) => String(s.id) === field('ServiceId').value);
        if (service && field('Duration') && !current) {
            field('Duration').value = String(service.durationMinutes);
        }
        loadPackages();
    });

    if (repeatBox) {
        field('RepeatFrequency').addEventListener('change', syncRepeat);
        field('Date').addEventListener('change', syncRepeat);
    }

    search.addEventListener('input', () => {
        window.clearTimeout(searchTimer);
        searchTimer = window.setTimeout(async () => {
            const term = search.value.trim();
            if (term.length < 2) {
                results.replaceChildren();
                return;
            }
            const result = await getJson(`/app/diary/customers?q=${encodeURIComponent(term)}`);
            results.replaceChildren();
            if (!result.ok) {
                return;
            }
            if (result.data.length === 0) {
                const empty = document.createElement('li');
                empty.className = 'list-group-item small text-body-secondary';
                empty.textContent = i18n.t('Diary.Editor.NoMatches');
                results.append(empty);
            }
            for (const customer of result.data) {
                const item = document.createElement('li');
                item.className = 'list-group-item p-0';
                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'list-group-item-action kb-customer-option';
                button.dataset.kbCustomer = String(customer.id);
                button.textContent = customer.detail ? `${customer.name} · ${customer.detail}` : customer.name;
                button.addEventListener('click', () => setCustomer(customer.id, customer.name));
                item.append(button);
                results.append(item);
            }
        }, 250);
    });

    return { openNew, openExisting };
}
