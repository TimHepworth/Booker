// Shows server-rendered toasts and creates new ones from JavaScript.
export function showServerToasts() {
    document.querySelectorAll('[data-kb-autoshow]').forEach((element) => {
        window.bootstrap?.Toast.getOrCreateInstance(element).show();
    });
}

export function showToast(message) {
    let container = document.querySelector('.toast-container[data-kb-js]');
    if (!container) {
        container = document.createElement('div');
        container.className = 'toast-container position-fixed bottom-0 end-0 p-3';
        container.dataset.kbJs = 'true';
        document.body.appendChild(container);
    }
    const toast = document.createElement('div');
    toast.className = 'toast align-items-center border-0 kb-toast';
    toast.setAttribute('role', 'status');
    toast.setAttribute('aria-live', 'polite');
    const body = document.createElement('div');
    body.className = 'toast-body';
    body.textContent = message;
    toast.appendChild(body);
    container.appendChild(toast);
    window.bootstrap?.Toast.getOrCreateInstance(toast).show();
    toast.addEventListener('hidden.bs.toast', () => toast.remove());
}
