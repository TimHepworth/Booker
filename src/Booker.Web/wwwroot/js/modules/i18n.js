// Structured localisation for JavaScript (spec §20). Strings come from /i18n/{culture}.json,
// generated from RESX keys that start with "Js.". Usage: await i18n.ready; i18n.t('Theme.Saved')
const culture = document.querySelector('meta[name="kb-culture"]')?.content || document.documentElement.lang || 'en-GB';
let strings = {};

const ready = fetch(`/i18n/${encodeURIComponent(culture)}.json`, { credentials: 'same-origin' })
    .then((response) => (response.ok ? response.json() : {}))
    .then((data) => { strings = data; })
    .catch(() => { strings = {}; });

function t(key, ...args) {
    const template = strings[key] ?? key;
    return template.replace(/\{(\d+)\}/g, (match, index) => (args[index] !== undefined ? String(args[index]) : match));
}

function formatDate(date, options) {
    return new Intl.DateTimeFormat(culture, options).format(date);
}

function formatNumber(value, options) {
    return new Intl.NumberFormat(culture, options).format(value);
}

export const i18n = { culture, ready, t, formatDate, formatNumber };
