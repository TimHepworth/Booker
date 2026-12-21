// The appointment editor: a Bootstrap offcanvas with a server-rendered form. Which fields show depends on the
// configuration (staff, resources, locations, variable durations, the business's appointment fields). It is also
// the accessible alternative to dragging: date, time, length and column can all be changed here.
import { getJson, postForm } from '../http.js';
import { i18n } from '../i18n.js';

export function createEditor({ config, root, context, onSaved }) {
    const form = root.querySelector('form');
    const field = (name) => form.elements.namedItem(name);
    const q = (selector) => root.querySelector(selector);
    const panel = window.bootstrap?.Offcanvas.getOrCreateInstance(root);
    const error = q('[data-kb-editor-error]');
    const results = q('[data-kb-customer-results]');
    const search = q('[data-kb-customer-search]');
    const chosen = q('[data-kb-customer-chosen]');
    let current = null;
    let searchTimer = null;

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

    function openNew({ date, time, columnKind, columnId }) {
        current = null;
        prepare();
        q('[data-kb-editor-title]').textContent = i18n.t('Diary.Editor.New', config.terms.appointment);
        q('[data-kb-editor-existing]').hidden = true;
        q('[data-kb-editor-status]').hidden = true;
        q('[data-kb-editor-cancel]').hidden = true;
        setCustomer(null, null);
        field('RowVersion').value = '';
        field('Date').value = date;
        field('Time').value = time;
        if (config.services.length === 1) {
            field('ServiceId').value = String(config.services[0].id);
        }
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
        panel.show();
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
        const result = await postForm(`/app/diary/appointments/${current.id}/status`, { status: 'Cancelled', rowVersion: field('RowVersion').value });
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
    });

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
