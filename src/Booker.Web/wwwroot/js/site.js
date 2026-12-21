// Entry module loaded on every page.
import { initTheme } from './modules/theme.js';
import { showServerToasts } from './modules/toast.js';

initTheme();
showServerToasts();

const poll = document.querySelector('[data-kb-poll]');
if (poll) {
    import('./modules/poll.js').then(({ startPolling }) => startPolling(poll));
}

if (document.querySelector('[data-kb-sms-preview-source]')) {
    import('./modules/sms-preview.js').then(({ initSmsPreviews }) => initSmsPreviews());
}
