// Copies text. Pages opened over the outreach Wi-Fi are not "secure", so the browser's own clipboard may be missing there.
window.renaissanceCopy = async text => {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        const area = document.createElement("textarea");
        area.value = text;
        area.style.position = "fixed";
        area.style.opacity = "0";
        document.body.append(area);
        area.select();
        const copied = document.execCommand("copy");
        area.remove();
        return copied;
    }
};

window.renaissanceCloseMainNav = () => {
    const shell = document.querySelector(".ren-shell-with-sidebar");
    if (shell) {
        shell.classList.remove("sidebar-open");
    }

    const el = document.getElementById("mainNav");
    if (!el) {
        return;
    }

    el.classList.remove("is-open", "show");

    if (typeof bootstrap !== "undefined") {
        const instance = bootstrap.Collapse.getInstance(el);
        if (instance) {
            instance.hide();
        }
    }
};

window.renaissanceSyncHeaderHeight = () => {
    window.renaissanceSyncShellMetrics();
};

window.renaissanceSyncShellMetrics = () => {
    const root = document.documentElement;
    const mobileBar = document.querySelector(".ren-mobile-bar");

    if (mobileBar && getComputedStyle(mobileBar).display !== "none") {
        const height = Math.ceil(mobileBar.getBoundingClientRect().height);
        root.style.setProperty("--ren-header-height", `${height}px`);
    } else if (window.matchMedia("(min-width: 992px)").matches) {
        root.style.setProperty("--ren-header-height", "0px");
    }

    // Desktop sidebar offset is CSS-driven (expanded vs collapsed).
    // Clear any stale inline pad so collapse/expand cannot desync content.
    if (window.matchMedia("(min-width: 992px)").matches) {
        root.style.removeProperty("--ren-shell-pad");
    } else {
        root.style.removeProperty("--ren-shell-pad");
    }
};

window.renaissanceIsDesktopShell = () => window.matchMedia("(min-width: 992px)").matches;

window.renaissanceGetSidebarCollapsed = () => {
    try {
        // Collapsed icon rail is desktop-only; ignore preference on phone/tablet drawer.
        if (!window.renaissanceIsDesktopShell()) {
            return false;
        }
        return localStorage.getItem("ren-sidebar-collapsed") === "1";
    } catch {
        return false;
    }
};

window.renaissanceSetSidebarCollapsed = (collapsed) => {
    try {
        localStorage.setItem("ren-sidebar-collapsed", collapsed ? "1" : "0");
    } catch {
        /* ignore */
    }
};

window.renaissanceDownloadBytes = (fileName, contentType, byteArray) => {
    const blob = new Blob([new Uint8Array(byteArray)], { type: contentType });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
};

window.renaissanceCopyText = async (text) => {
    await navigator.clipboard.writeText(text);
};

(function () {
    const hideDelayMs = 900;
    const timers = new WeakMap();

    function markScrolling(element) {
        if (!(element instanceof Element)) {
            return;
        }

        element.classList.add('is-scrolling');

        const existing = timers.get(element);
        if (existing) {
            clearTimeout(existing);
        }

        timers.set(
            element,
            setTimeout(() => {
                element.classList.remove('is-scrolling');
                timers.delete(element);
            }, hideDelayMs)
        );
    }

    function onScroll(event) {
        const target = event.target;
        if (target === document) {
            markScrolling(document.documentElement);
            return;
        }

        if (target instanceof Element) {
            markScrolling(target);
        }
    }

    function syncHeader() {
        window.renaissanceSyncHeaderHeight();
    }

    window.addEventListener(
        'scroll',
        () => markScrolling(document.documentElement),
        { passive: true }
    );
    document.addEventListener('scroll', onScroll, { passive: true, capture: true });
    window.addEventListener('resize', syncHeader, { passive: true });
    document.addEventListener('DOMContentLoaded', syncHeader);
    syncHeader();
})();

// Cuts the empty white or clear border off MedReach's uploaded logo, so the logo itself fills the space it is given.
(() => {
    const trim = img => {
        const { naturalWidth: w, naturalHeight: h } = img;
        if (!w || !h) {
            return;
        }

        const canvas = document.createElement('canvas');
        canvas.width = w;
        canvas.height = h;
        const ctx = canvas.getContext('2d', { willReadFrequently: true });
        ctx.drawImage(img, 0, 0);
        const px = ctx.getImageData(0, 0, w, h).data;
        let left = w, top = h, right = -1, bottom = -1;
        for (let y = 0; y < h; y++) {
            for (let x = 0; x < w; x++) {
                const i = (y * w + x) * 4;
                if (px[i + 3] > 12 && Math.min(px[i], px[i + 1], px[i + 2]) < 235) {
                    left = Math.min(left, x);
                    right = Math.max(right, x);
                    top = Math.min(top, y);
                    bottom = y;
                }
            }
        }

        const width = right - left + 1;
        const height = bottom - top + 1;
        // Nothing to see, or already close to the edges.
        if (right < 0 || (width > w * 0.97 && height > h * 0.97)) {
            return;
        }

        canvas.width = width;
        canvas.height = height;
        ctx.drawImage(img, -left, -top);
        img.src = canvas.toDataURL('image/png');
    };

    document.addEventListener('load', e => {
        if (e.target.matches?.('.is-full .brand-logo')) {
            try {
                trim(e.target);
            } catch {
                // The logo is shown as it was uploaded.
            }
        }
    }, true);
})();
