window.renaissanceCloseMainNav = () => {
    const el = document.getElementById('fieldNav');
    if (!el || typeof bootstrap === 'undefined') {
        return;
    }

    const instance = bootstrap.Collapse.getInstance(el);
    if (instance) {
        instance.hide();
        return;
    }

    if (el.classList.contains('show')) {
        el.classList.remove('show');
        document.querySelectorAll('[data-bs-target="#fieldNav"]').forEach((btn) => {
            btn.setAttribute('aria-expanded', 'false');
            btn.classList.add('collapsed');
        });
    }
};

window.renaissanceSyncHeaderHeight = () => {
    const header = document.querySelector('.ren-header');
    if (!header) {
        return;
    }

    const height = Math.ceil(header.getBoundingClientRect().height);
    document.documentElement.style.setProperty('--ren-header-height', `${height}px`);
};

(function () {
    function syncHeader() {
        window.renaissanceSyncHeaderHeight();
    }

    window.addEventListener('resize', syncHeader, { passive: true });
    document.addEventListener('DOMContentLoaded', syncHeader);
    syncHeader();
})();

// The Android app can look around on the Wi-Fi and stay on it. In a browser these do nothing.
window.medreachDevice = (() => {
    const app = window.MedReachAndroid;
    const waiting = new Map();
    let last = 0;
    return {
        version: () => app ? app.version() : null,
        stayOnWifi: (value) => { app?.stayOnWifi(value); },
        near: (code) => !app ? { hosts: [], networks: [] } : new Promise((resolve) => {
            const question = ++last;
            waiting.set(question, resolve);
            app.near(question, code || '');
            setTimeout(() => window.medreachDevice.answer(question, { hosts: [], networks: [] }), 4000);
        }),
        answer: (question, found) => {
            waiting.get(question)?.(found);
            waiting.delete(question);
        }
    };
})();

// A logo is shown small, so only a small copy is kept on the tablet.
window.medreachShrinkLogo = async function (url) {
    const image = new Image();
    image.src = url;
    await image.decode();
    const scale = Math.min(1, 480 / image.naturalWidth, 160 / image.naturalHeight);
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
    canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL('image/png');
};

// Leaving a box can show or hide something above a button, such as the income box after an adult's age. The button then
// moves while the finger is still on it and the tap lands beside it, so the tap is given to the button that was pressed.
(function () {
    let pressed = null;
    window.addEventListener('pointerdown', (e) => {
        const button = e.isPrimary && e.button === 0 ? e.target.closest?.('button, a[href]') : null;
        pressed = button ? { button, x: e.clientX, y: e.clientY, at: e.timeStamp } : null;
    }, true);
    window.addEventListener('pointercancel', () => { pressed = null; }, true);
    window.addEventListener('click', (e) => {
        const press = pressed;
        pressed = null;
        if (!press || !e.isTrusted || e.detail === 0 || press.button.contains(e.target) || !press.button.isConnected
            || press.button.disabled || e.timeStamp - press.at > 1500
            || Math.hypot(e.clientX - press.x, e.clientY - press.y) > 12) {
            return;
        }

        e.preventDefault();
        e.stopImmediatePropagation();
        press.button.click();
    }, true);
})();
