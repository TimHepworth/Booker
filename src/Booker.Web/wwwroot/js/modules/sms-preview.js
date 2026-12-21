// Live SMS preview (spec §26): while the owner edits a message template, the server renders it with sample values
// and returns the text, characters, encoding, segments and credits. Requests are debounced, and an answer that
// arrives after a newer one is ignored, so the preview always matches what is in the box.
import { postForm } from './http.js';

export function createPreviewer({ fetchPreview, render, delayMs = 300, setTimer = setTimeout, clearTimer = clearTimeout }) {
    let timer = null;
    let latest = 0;
    return function update(template) {
        if (timer !== null) {
            clearTimer(timer);
        }
        timer = setTimer(async () => {
            timer = null;
            latest += 1;
            const ticket = latest;
            const result = await fetchPreview(template);
            if (ticket === latest && result) {
                render(result);
            }
        }, delayMs);
    };
}

export function initSmsPreviews(root = document, url = '/app/sms/settings/preview') {
    root.querySelectorAll('[data-kb-sms-preview-source]').forEach((box) => {
        const card = box.closest('form');
        const text = card?.querySelector('[data-kb-sms-preview-text]');
        const stats = card?.querySelector('[data-kb-sms-preview-stats]');
        if (!text || !stats) {
            return;
        }
        const culture = box.dataset.kbSmsPreviewCulture;
        const update = createPreviewer({
            fetchPreview: async (template) => {
                const { ok, data } = await postForm(url, { template, culture });
                return ok ? data : null;
            },
            render: (data) => {
                text.textContent = data.text;
                stats.textContent = data.summary;
                stats.dataset.kbSmsSegments = String(data.segments);
                stats.dataset.kbSmsEncoding = data.encoding;
                if (data.nonGsm && data.nonGsm.length > 0) {
                    const note = document.createElement('span');
                    note.className = 'd-block';
                    note.dataset.kbSmsNonGsm = '';
                    note.textContent = stats.closest('[data-kb-sms-wording]')?.dataset.kbSmsNonGsmLabel?.replace('{0}', data.nonGsm.join(' ')) ?? data.nonGsm.join(' ');
                    stats.append(note);
                }
            },
        });
        box.addEventListener('input', () => update(box.value));
        box.dataset.kbSmsPreviewReady = '';
    });
}
