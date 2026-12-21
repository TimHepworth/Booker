// Waits for the server to finish something the page cannot see (a Stripe payment or subscription confirmed by a
// webhook): polls data-kb-poll every two seconds and reloads the page once the state is no longer
// data-kb-poll-while. After two minutes it stops and shows [data-kb-poll-timeout].
import { getJson } from './http.js';

export function startPolling(element, { intervalMs = 2000, attempts = 60 } = {}) {
    const url = element.dataset.kbPoll;
    const waiting = element.dataset.kbPollWhile;
    let left = attempts;
    const tick = async () => {
        const { ok, data } = await getJson(url);
        if (ok && data && data.state !== waiting) {
            window.location.reload();
            return;
        }
        left -= 1;
        if (left > 0) {
            window.setTimeout(tick, intervalMs);
        } else {
            document.querySelectorAll('[data-kb-poll-timeout]').forEach((note) => { note.hidden = false; });
        }
    };
    window.setTimeout(tick, intervalMs);
}
