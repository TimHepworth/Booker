// Fetch helper that adds the antiforgery header to unsafe requests.
const token = document.querySelector('meta[name="request-verification-token"]')?.content;

export async function post(url, data) {
    const body = new URLSearchParams(data);
    const response = await fetch(url, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { RequestVerificationToken: token ?? '', 'Content-Type': 'application/x-www-form-urlencoded' },
        body,
    });
    if (!response.ok) {
        throw new Error(`Request failed with status ${response.status}`);
    }
    return response;
}

// JSON helpers for the diary and other interactive screens. They never throw for a refused request: the caller gets
// { ok, status, data } and shows data.message (already localised by the server).
async function read(response) {
    const type = response.headers.get('Content-Type') ?? '';
    const data = type.includes('json') ? await response.json().catch(() => null) : null;
    return { ok: response.ok, status: response.status, data };
}

export async function getJson(url) {
    try {
        const response = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
        return await read(response);
    } catch {
        return { ok: false, status: 0, data: null };
    }
}

export async function postForm(url, data) {
    const body = data instanceof FormData ? new URLSearchParams(data) : new URLSearchParams(Object.entries(data).filter(([, v]) => v !== undefined && v !== null));
    try {
        const response = await fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { RequestVerificationToken: token ?? '', 'Content-Type': 'application/x-www-form-urlencoded', Accept: 'application/json' },
            body,
        });
        return await read(response);
    } catch {
        return { ok: false, status: 0, data: null };
    }
}
