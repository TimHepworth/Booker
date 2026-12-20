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
