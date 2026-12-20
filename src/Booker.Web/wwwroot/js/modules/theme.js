// Light / dark / system theme switching (spec §19). The initial mode is applied by the inline
// script in _ThemeHead before CSS loads, so there is no flash. This module handles changes.
import { post } from './http.js';
import { i18n } from './i18n.js';
import { showToast } from './toast.js';

const root = document.documentElement;
const media = window.matchMedia('(prefers-color-scheme: dark)');
const isAuthenticated = document.querySelector('meta[name="kb-authenticated"]')?.content === 'true';

function resolve(preference) {
    return preference === 'Dark' || (preference === 'System' && media.matches) ? 'dark' : 'light';
}

export function currentPreference() {
    return root.getAttribute('data-theme-pref') || 'System';
}

export function applyTheme(preference) {
    root.setAttribute('data-theme-pref', preference);
    root.setAttribute('data-bs-theme', resolve(preference));
    document.querySelectorAll('[data-kb-theme-value]').forEach((button) => {
        const active = button.dataset.kbThemeValue === preference;
        button.classList.toggle('active', active);
        button.setAttribute('aria-pressed', active ? 'true' : 'false');
    });
    document.dispatchEvent(new CustomEvent('kb:themechange', { detail: { preference, mode: resolve(preference) } }));
}

async function choose(preference) {
    applyTheme(preference);
    try { localStorage.setItem('kb-theme', preference); } catch { /* storage may be unavailable */ }
    if (isAuthenticated) {
        try {
            await post('/preferences/theme', { theme: preference });
        } catch {
            await i18n.ready;
            showToast(i18n.t('Theme.SaveFailed'));
        }
    }
}

export function initTheme() {
    applyTheme(currentPreference());
    document.querySelectorAll('[data-kb-theme-value]').forEach((button) => {
        button.addEventListener('click', () => choose(button.dataset.kbThemeValue));
    });
    media.addEventListener('change', () => {
        if (currentPreference() === 'System') {
            applyTheme('System');
        }
    });
}
