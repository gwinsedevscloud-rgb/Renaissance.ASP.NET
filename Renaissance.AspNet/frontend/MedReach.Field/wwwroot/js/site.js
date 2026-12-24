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
